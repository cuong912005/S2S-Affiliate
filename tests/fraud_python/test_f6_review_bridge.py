import json
import os
from datetime import datetime, timedelta, timezone
from pathlib import Path
from uuid import uuid4

import pytest
from fastapi.testclient import TestClient

from app import main
from fraud_shared.models import FraudReviewResolveRequest
from fraud_shared.repository import FraudRepository, RepositoryConflictError
from fraud_shared.review_bridge import dispatch_review_commands


@pytest.fixture
def review_database():
    url = os.getenv("INTEGRATION_FRAUD_DB")
    if not url:
        pytest.skip("Set INTEGRATION_FRAUD_DB to run PostgreSQL review command tests")
    import psycopg
    from psycopg import sql
    schema = "f6_" + uuid4().hex
    with psycopg.connect(url, autocommit=True) as connection:
        connection.execute(sql.SQL("create schema {}").format(sql.Identifier(schema)))

    class ScopedRepository(FraudRepository):
        def _connect(self):
            return psycopg.connect(url, options=f"-c search_path={schema}")

    repository = ScopedRepository(url)
    root = Path(__file__).resolve().parents[2]
    try:
        with repository._connect() as connection:
            for script in ["008_fraud_detection.sql", "fraud/011_realtime_pipeline.sql", "fraud/012_ml_lifecycle.sql", "fraud/013_review_commands.sql"]:
                connection.execute((root / "deploy/database" / script).read_text(encoding="utf-8"))
            evaluation, case, target, actor = uuid4(), uuid4(), uuid4(), uuid4()
            now = datetime.now(timezone.utc)
            connection.execute("insert into fraud_results(id,object_type,object_id,risk_score,decision,evaluated_at,created_at) values(%s,'Conversion',%s,90,2,%s,%s)", (evaluation, target, now, now))
            connection.execute("insert into fraud_review_cases(id,evaluation_id,object_type,object_id,risk_score,priority,status,due_at,created_at,updated_at) values(%s,%s,'Conversion',%s,90,'High','Open',%s,%s,%s)", (case, evaluation, target, now + timedelta(days=1), now, now))
        request = FraudReviewResolveRequest(resolution="Valid", action="Reopen", expectedUpdatedAt=now, expectedConversionVersion="AAAAAAAAAAAAAAAAAAAAAA==", idempotencyKey="decision", note="Evidence reviewed")
        yield repository, case, actor, request
    finally:
        with psycopg.connect(url, autocommit=True) as connection:
            connection.execute(sql.SQL("drop schema {} cascade").format(sql.Identifier(schema)))


def test_resolution_permission_is_distinct_from_rule_management(policy_backend):
    policy_backend["permissions"] = {"fraud-rules.change-status", "fraud-rules.read"}
    response = TestClient(main.app).post(f"/api/v1/fraud/reviews/{uuid4()}/resolve", json={}, headers={"Authorization": "Bearer regression-token", "X-User-Role": "Admin"})
    assert response.status_code == 403
    assert json.loads(policy_backend["calls"][-1].content)["permission"] == "fraud-reviews.resolve"


def test_resolution_uses_actor_from_trusted_authorization(policy_backend, monkeypatch):
    policy_backend["permissions"].add("fraud-reviews.resolve")
    received = []
    class FakeRepository:
        def resolve_review(self, review, request, actor):
            received.append(str(actor))
            return {"applicationStatus": "Pending"}
    monkeypatch.setattr(main, "_require_repository", lambda: FakeRepository())
    response = TestClient(main.app).post(f"/api/v1/fraud/reviews/{uuid4()}/resolve", json={"resolution": "Valid", "expectedUpdatedAt": datetime.now(timezone.utc).isoformat(), "idempotencyKey": "test", "note": "review"}, headers={"Authorization": "Bearer regression-token", "X-User-Id": str(uuid4())})
    assert response.status_code == 200
    assert received == ["10000000-0000-0000-0000-000000000001"]


def test_review_resolution_and_durable_command_are_atomic_and_idempotent(review_database):
    repository, case, actor, request = review_database
    result = repository.resolve_review(case, request, actor)
    assert result["applicationStatus"] == "Pending"
    assert repository.resolve_review(case, request, actor) == result
    with pytest.raises(RepositoryConflictError):
        repository.resolve_review(case, request.model_copy(update={"note": "different decision"}), actor)
    with repository._connect() as connection:
        assert connection.execute("select count(*) from fraud_review_commands").fetchone()[0] == 1
        assert connection.execute("select status from fraud_review_cases where id=%s", (case,)).fetchone()[0] == "Resolved"
        assert connection.execute("select count(*) from fraud_labels").fetchone()[0] == 0


def test_failed_command_insert_rolls_back_review_resolution(review_database):
    repository, case, actor, request = review_database
    with repository._connect() as connection:
        connection.execute("create function fail_command() returns trigger language plpgsql as $$ begin raise exception 'test failure'; end $$; create trigger fail_command before insert on fraud_review_commands for each row execute function fail_command()")
    with pytest.raises(Exception):
        repository.resolve_review(case, request, actor)
    with repository._connect() as connection:
        assert connection.execute("select status from fraud_review_cases where id=%s", (case,)).fetchone()[0] == "Open"
        assert connection.execute("select count(*) from fraud_review_commands").fetchone()[0] == 0


def test_broker_failure_retries_same_command_and_core_conflict_is_never_applied(review_database):
    repository, case, actor, request = review_database
    result = repository.resolve_review(case, request, actor)
    def unavailable(*args):
        raise ConnectionError("broker down")
    with pytest.raises(ConnectionError):
        dispatch_review_commands(repository, None, unavailable)
    assert repository.review_application(case)["deliveryStatus"] == "Retrying"
    with repository._connect() as connection:
        connection.execute("update fraud_review_commands set next_attempt_at=now()")
    published = []
    dispatch_review_commands(repository, None, lambda producer, topic, key, body: published.append((topic, json.loads(body))))
    assert published[0][0] == "fraud.review.resolved.v1"
    assert published[0][1]["commandId"] == result["commandId"]
    assert repository.review_application(case)["applicationStatus"] == "Pending"
    ack = {"schemaVersion": 1, "commandId": result["commandId"], "reviewId": str(case), "objectId": result["objectId"], "applicationStatus": "Conflict", "resultCode": "stale_row_version"}
    assert repository.apply_review_ack(ack)
    assert not repository.apply_review_ack(ack)
    assert repository.review_application(case)["applicationStatus"] == "Conflict"
    with pytest.raises(RepositoryConflictError):
        repository.apply_review_ack({**ack, "applicationStatus": "Applied"})
