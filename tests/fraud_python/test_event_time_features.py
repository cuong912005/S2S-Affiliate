"""Event-time correctness, online/training parity and durable retry inputs."""
import csv
import importlib.util
import json
import os
import sys
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
from pathlib import Path
from uuid import uuid4

import pytest

from fraud_shared.behavior_history import BehaviorHistory
from fraud_shared.event_mapping import evaluation_request
from fraud_shared.feature_engine import FeatureExtractor
from fraud_shared.ml.feature_schema import build_model_features
from fraud_shared.models import FraudEvaluationRequest
from fraud_shared.redis_features import RedisFeatureSnapshotCache
from fraud_shared.repository import FraudRepository, RepositoryConflictError

ROOT = Path(__file__).resolve().parents[2]
NOW = datetime(2026, 11, 8, 10, tzinfo=timezone.utc)
CAMPAIGN, PUBLISHER = uuid4(), uuid4()


def request(seconds=0, kind="Conversion", **changes):
    values = dict(objectType=kind, objectId=uuid4(), campaignId=CAMPAIGN, publisherId=PUBLISHER,
        ipAddress="203.0.113.10", userAgent="Mozilla Chrome/100", orderAmount=100 if kind == "Conversion" else None,
        occurredAt=NOW + timedelta(seconds=seconds), metadata={"currency": "VND", "orderId": "order-A", "deviceId": "device-A", "signatureValid": "true"})
    values.update(changes)
    return FraudEvaluationRequest(**values)


def test_event_snapshot_enriches_without_click_delivery_and_reads_legacy():
    payload = dict(eventId=str(uuid4()), schemaVersion=2, conversionId=str(uuid4()), clickId=str(uuid4()),
        campaignId=str(CAMPAIGN), publisherId=str(PUBLISHER), orderId="A", orderAmount=200, commissionAmount=20,
        convertedAt="2026-11-08T10:00:00Z", clickedAt="2026-11-08T16:59:30+07:00",
        ipAddress="203.0.113.1", userAgent="Chrome/100", currency="VND", source="facebook", subId="ad-A", signatureValid=True)
    enriched = FeatureExtractor().enrich(evaluation_request("conversion.created", payload))
    assert enriched.features["click_to_conversion_seconds"] == 30
    assert enriched.features["signature_valid"] is True
    vector = build_model_features(enriched)
    assert (vector["channel"], vector["currency"], vector["browser_family"]) == ("facebook", "VND", "Chrome")
    assert enriched.metadata["subId"] == "ad-A"
    for key in ("clickedAt", "ipAddress", "userAgent", "currency", "source", "subId", "signatureValid"):
        payload.pop(key)
    payload["schemaVersion"] = 1
    legacy = FeatureExtractor().enrich(evaluation_request("conversion.created", payload))
    assert legacy.features["signature_valid"] is None
    assert build_model_features(legacy)["click_to_conversion_seconds"] == -1


def test_windows_exclude_current_future_and_same_time_and_include_lower_bound():
    history = BehaviorHistory()
    events = [request(-86401), request(-86400), request(-3600), request(-300), request(-1), request(0), request(1), request(-10, "Click")]
    for item in reversed(events):
        history.record(item)
        history.record(item)
    target = request()
    values = history.load_behavior_features(target)
    assert values["ip_conversion_count_5m"] == 2
    assert values["ip_conversion_count_1h"] == 3
    assert values["ip_conversion_count_24h"] == 4
    assert values["publisher_click_count_1h"] == 1
    assert values["publisher_conversion_rate_1h"] == 3
    # Lần gửi trước của chính đối tượng nghiệp vụ đích không được tính vào lịch sử của đối tượng đó.
    earlier_target = target.model_copy(update={"occurred_at": NOW - timedelta(seconds=5)})
    history.record(earlier_target)
    assert history.load_behavior_features(target) == values


def test_order_identity_is_campaign_scoped_and_amount_average_currency_scoped():
    history = BehaviorHistory()
    history.record(request(-5, orderAmount=100))
    history.record(request(-4, orderAmount=10000, campaignId=uuid4(), metadata={"currency": "USD", "orderId": "order-A"}))
    values = history.load_behavior_features(request(orderAmount=200))
    assert values["duplicate_order_count_30d"] == 1
    assert values["publisher_avg_amount_30d"] == 100
    assert values["amount_vs_publisher_avg_30d"] == 2


def test_timezones_and_future_click_are_not_fabricated_as_zero_duration():
    enriched = FeatureExtractor().enrich(request(occurredAt="2026-11-08T17:00:00+07:00",
        metadata={"clickTimestamp": "2026-11-08T10:00:01Z"}))
    assert enriched.occurred_at == NOW
    assert enriched.features["click_to_conversion_seconds"] is None
    assert enriched.features["invalid_click_time"] is True


def test_training_and_online_use_same_history_with_delayed_and_same_time_events(tmp_path):
    sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))
    from fraud_training.dataset import build_samples
    events = [("click", request(-10, "Click"), None, -10),
              ("normal", request(-5), 0, -5), ("same-time", request(-5), 1, -4),
              ("late", request(-20), 0, 1), ("fraud", request(0, orderAmount=200), 1, 0)]
    source = tmp_path / "events.csv"
    with source.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=["sample_id", "object_type", "order_amount", "occurred_at", "received_at", "metadata", "label", "ip_address", "user_agent"])
        writer.writeheader()
        for name, item, label, arrival in events:
            writer.writerow(dict(sample_id=name, object_type=item.object_type, order_amount=item.order_amount,
                occurred_at=item.occurred_at.isoformat(), received_at=(NOW + timedelta(seconds=arrival)).isoformat(),
                metadata=json.dumps({**item.metadata, "campaignId": str(item.campaign_id), "publisherId": str(item.publisher_id)}),
                label=label, ip_address=item.ip_address, user_agent=item.user_agent))
    samples, manifest = build_samples(source)
    expected, history = {}, BehaviorHistory()
    for name, item, label, arrival in sorted(events, key=lambda event: (event[3], event[1].occurred_at, event[0])):
        if label is not None:
            expected[name] = build_model_features(FeatureExtractor(history).enrich(item))
        history.record(item)
    assert {item.sample_id: item.features for item in samples} == expected
    assert manifest["availabilityTimeProvided"] is True


def test_training_refuses_legacy_schema_and_modified_snapshot(tmp_path):
    sys.path.insert(0, str(ROOT / "src/Services/FraudPython/training"))
    from fraud_training.dataset import TrainingSample, write_snapshot, validate_training_snapshot
    snapshot = tmp_path / "snapshot.jsonl"
    manifest_path = write_snapshot(snapshot, [TrainingSample("sample", NOW, 0, {"x": 1})], {})
    assert validate_training_snapshot(snapshot)["featureSchemaVersion"] == "conv_features_v2"
    manifest = json.loads(manifest_path.read_text())
    manifest_path.write_text(json.dumps({**manifest, "featureSchemaVersion": "conv_features_v1"}))
    with pytest.raises(ValueError, match="Rebuild"):
        validate_training_snapshot(snapshot)
    manifest_path.write_text(json.dumps(manifest))
    snapshot.write_text(snapshot.read_text() + "\n")
    with pytest.raises(ValueError, match="checksum"):
        validate_training_snapshot(snapshot)


@pytest.fixture
def event_database():
    url = os.getenv("INTEGRATION_FRAUD_DB")
    if not url:
        pytest.skip("Set INTEGRATION_FRAUD_DB for isolated PostgreSQL feature tests")
    import psycopg
    from psycopg import sql
    schema = "event_time_" + uuid4().hex
    with psycopg.connect(url, autocommit=True) as connection:
        connection.execute(sql.SQL("create schema {}").format(sql.Identifier(schema)))

    class ScopedRepository(FraudRepository):
        def _connect(self):
            return psycopg.connect(url, options=f"-c search_path={schema}")

    repository = ScopedRepository(url)
    try:
        with repository._connect() as connection:
            for script in ("008_fraud_detection.sql", "fraud/011_realtime_pipeline.sql", "fraud/012_ml_lifecycle.sql", "fraud/013_review_commands.sql", "fraud/014_event_time_features.sql"):
                connection.execute((ROOT / "deploy/database" / script).read_text(encoding="utf-8"))
            # Có thể chạy lại an toàn bước khởi tạo trực tiếp bằng Docker Compose.
            connection.execute((ROOT / "deploy/database/fraud/014_event_time_features.sql").read_text(encoding="utf-8"))
        yield repository
    finally:
        with psycopg.connect(url, autocommit=True) as connection:
            connection.execute(sql.SQL("drop schema {} cascade").format(sql.Identifier(schema)))


def persist(repository, item, event_id=None):
    event_id = event_id or uuid4()
    body = item.model_dump_json(by_alias=True)
    repository.begin_event(event_id, "test", 0, uuid4().int % (2**62), body, item, 2)
    return event_id


def test_postgres_and_training_history_are_identical(event_database):
    history = BehaviorHistory()
    events = [request(-86400), request(-300), request(-1, "Click"), request(0), request(10),
              request(-60, metadata={"currency": "USD", "orderId": "order-A", "signatureValid": "false"})]
    for item in events:
        persist(event_database, item)
        history.record(item)
    # Cùng một đối tượng nghiệp vụ nhưng khác ID sự kiện không được làm tăng số đếm.
    persist(event_database, events[1])
    assert event_database.load_behavior_features(request()) == history.load_behavior_features(request())


def test_snapshot_excludes_late_history_even_when_first_inference_is_delayed(event_database):
    persist(event_database, request(-1))
    target = request()
    event_id = persist(event_database, target)
    persist(event_database, request(-2))  # Đến sau khi sự kiện đích đã được nhận
    frozen = event_database.freeze_event_request(event_id, target)
    assert frozen.features["ip_conversion_count_5m"] == 1
    assert event_database.load_behavior_features(target)["ip_conversion_count_5m"] == 2
    assert event_database.freeze_event_request(event_id, target) == frozen
    assert event_database.prepare_replay(event_id)[0] == "test"
    assert event_database.freeze_event_request(event_id, target) == frozen
    with event_database._connect() as connection:
        with pytest.raises(Exception, match="immutable"):
            connection.execute("update fraud_event_feature_inputs set request_json='{}' where event_id=%s", (event_id,))
    # Xóa dữ liệu thô phải bảo toàn bằng chứng đặc trưng được lưu theo thời hạn riêng.
    with event_database._connect() as connection:
        connection.execute("delete from fraud_raw_events where event_id=%s", (event_id,))
    assert event_database.freeze_event_request(event_id, target) == frozen


def test_concurrent_freeze_and_cache_loss_keep_identical_inputs(event_database):
    target = request()
    event_id = persist(event_database, target)
    with ThreadPoolExecutor(max_workers=2) as executor:
        left, right = list(executor.map(lambda _: event_database.freeze_event_request(event_id, target), range(2)))
    assert left == right

    class BrokenCache:
        def get(self, key):
            raise ConnectionError("cache unavailable")
        def put(self, *args):
            raise ConnectionError("cache unavailable")

    assert event_database.freeze_event_request(event_id, target, BrokenCache()) == left
    with pytest.raises(RepositoryConflictError):
        persist(event_database, request(orderAmount=999), event_id)


def test_legacy_retry_position_does_not_collide_with_another_source_event(event_database):
    left, right = request(-1), request()
    first, second = uuid4(), uuid4()
    event_database.begin_event(first, "conversion.created", 0, 1, left.model_dump_json(by_alias=True), left, 1)
    event_database.begin_event(second, "conversion.created", 0, 2, right.model_dump_json(by_alias=True), right, 1)
    # Thông điệp thử lại cũ có thể có offset ở topic thử lại trùng offset của một nguồn khác.
    event_database.begin_event(first, "conversion.created", 0, 2, left.model_dump_json(by_alias=True), left, 1)
    with event_database._connect() as connection:
        assert connection.execute("select count(*) from fraud_raw_events").fetchone()[0] == 2


def test_legacy_conversion_uses_available_click_projection_without_cross_campaign_join(event_database):
    click = request(-30, "Click")
    body = dict(clickId=str(click.object_id), trackingLinkId=str(uuid4()), campaignId=str(CAMPAIGN),
        publisherId=str(PUBLISHER), clickedAt=click.occurred_at.isoformat(), ipAddress=click.ip_address,
        userAgent=click.user_agent, source="historical-source", subId="historical-ad", schemaVersion=2)
    event_database.begin_event(uuid4(), "click.received", 0, 1, json.dumps(body), click, 2)
    target = request(ipAddress=None, userAgent=None, metadata={"contextVersion": "1", "clickId": str(click.object_id)})
    frozen = event_database.freeze_event_request(persist(event_database, target), target)
    assert frozen.ip_address == click.ip_address
    assert frozen.features["click_to_conversion_seconds"] == 30
    assert frozen.metadata["source"] == "historical-source"
    wrong_owner = target.model_copy(update={"campaign_id": uuid4()})
    wrong = event_database.freeze_event_request(persist(event_database, wrong_owner), wrong_owner)
    assert wrong.ip_address is None
    assert wrong.metadata["contextOrigin"] == "legacy-missing"


def test_legacy_saved_decision_is_replayed_without_inventing_feature_inputs(event_database):
    from fraud_shared.models import FraudEvaluationResponse
    target = request()
    event_id = persist(event_database, target)
    event_database.save_result(event_id, target, FraudEvaluationResponse(decision="Valid", riskScore=0, matchedRules=[]))
    output = json.loads(event_database.load_event_output(event_id))
    assert output["evaluationId"] == str(event_id)
    assert output["decision"] == "Valid"
    with event_database._connect() as connection:
        assert connection.execute("select count(*) from fraud_event_feature_inputs").fetchone()[0] == 0


def test_real_redis_cache_is_optional_and_rebuildable(event_database):
    url = os.getenv("INTEGRATION_REDIS_URL")
    if not url:
        pytest.skip("Set INTEGRATION_REDIS_URL for real cache parity")
    from redis import Redis
    client = Redis.from_url(url, decode_responses=True)
    cache = RedisFeatureSnapshotCache(client)
    target = request()
    event_id = persist(event_database, target)
    try:
        frozen = event_database.freeze_event_request(event_id, target, cache)
        assert cache.get(event_id) == frozen
        client.delete(cache._key(event_id))
        persist(event_database, request(-1))
        assert event_database.freeze_event_request(event_id, target, cache) == frozen
    finally:
        client.delete(cache._key(event_id))


def test_worker_retries_persisted_output_without_rescoring(event_database, monkeypatch):
    worker = load_worker(event_database, monkeypatch)
    payload = dict(schemaVersion=2, eventId=str(uuid4()), campaignId=str(CAMPAIGN), publisherId=str(PUBLISHER),
        conversionId=str(uuid4()), orderId="retry-order", orderAmount=100, commissionAmount=10,
        convertedAt=NOW.isoformat(), clickedAt=(NOW - timedelta(seconds=20)).isoformat(), currency="VND", signatureValid=True)

    class Producer:
        fail = True
        bodies = []
        def produce(self, topic, key, value, on_delivery):
            self.bodies.append(value)
            on_delivery(None, None)
        def flush(self, timeout):
            return 1 if self.fail else 0

    producer = Producer()
    with pytest.raises(RuntimeError, match="publish failed"):
        worker.process_message("conversion.created", 0, 1, json.dumps(payload), payload, producer)
    def rescore_forbidden(*args):
        raise AssertionError("A saved output must never be rescored")
    monkeypatch.setattr(worker.evaluator, "evaluate", rescore_forbidden)
    producer.fail = False
    assert worker.process_message("conversion.created", 0, 2, json.dumps(payload, separators=(",", ":")), payload, producer)
    assert producer.bodies[0] == producer.bodies[1]
    assert not worker.process_message("conversion.created", 0, 3, json.dumps(payload), payload, producer)
    event_id = worker._result_id("conversion.created", payload, worker.to_evaluation_request("conversion.created", payload))
    event_database.prepare_replay(event_id)
    assert worker.process_message("conversion.created", 0, 4, json.dumps(payload), payload, producer)
    assert producer.bodies[2] == producer.bodies[0]


def load_worker(repository, monkeypatch):
    pytest.importorskip("confluent_kafka")
    for key in ("DATABASE_URL", "REDIS_URL", "RAW_EVENT_ARCHIVE_DIR"):
        monkeypatch.delenv(key, raising=False)
    monkeypatch.setenv("FRAUD_REQUIRE_DATABASE", "false")
    monkeypatch.setenv("FRAUD_STORAGE_ENABLED", "false")
    monkeypatch.setenv("LLM_ENABLED", "false")
    path = ROOT / "src/Services/FraudPython/fraud-worker/app/main.py"
    spec = importlib.util.spec_from_file_location("event_time_worker", path)
    worker = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(worker)
    worker.repository = repository
    worker.raw_archive = None
    worker.redis_feature_store = None
    return worker


def test_real_kafka_conversion_before_click_and_replay(event_database, monkeypatch):
    bootstrap = os.getenv("INTEGRATION_KAFKA")
    if not bootstrap:
        pytest.skip("Set INTEGRATION_KAFKA for real broker round-trip")
    from time import monotonic
    from confluent_kafka import Consumer, Producer
    from confluent_kafka.admin import AdminClient, NewTopic
    worker = load_worker(event_database, monkeypatch)
    prefix = "event-time-" + uuid4().hex
    click_topic, conversion_topic, output_topic = [prefix + suffix for suffix in ("-click", "-conversion", "-result")]
    topics = [click_topic, conversion_topic, output_topic]
    admin = AdminClient({"bootstrap.servers": bootstrap})
    for future in admin.create_topics([NewTopic(topic, 1, 1) for topic in topics]).values():
        future.result(timeout=30)
    worker.CLICK_TOPIC, worker.CONVERSION_TOPIC, worker.FRAUD_TOPIC = topics
    producer = Producer({"bootstrap.servers": bootstrap})
    consumers = []

    def consume(topic, key=None):
        consumer = Consumer({"bootstrap.servers": bootstrap, "group.id": prefix + uuid4().hex,
            "auto.offset.reset": "earliest", "enable.auto.commit": False})
        consumers.append(consumer)
        consumer.subscribe([topic])
        deadline = monotonic() + 30
        while monotonic() < deadline:
            message = consumer.poll(0.5)
            if message is not None and not message.error() and (key is None or message.key().decode() == key):
                return message
        raise AssertionError("Expected Kafka record was not delivered")

    click_id, conversion_id = str(uuid4()), str(uuid4())
    common = dict(schemaVersion=2, campaignId=str(CAMPAIGN), publisherId=str(PUBLISHER),
        ipAddress="203.0.113.10", userAgent="Chrome/100", source="snapshot-source", subId="snapshot-ad")
    conversion = dict(common, eventId=str(uuid4()), conversionId=conversion_id, clickId=click_id,
        orderId="kafka-order", orderAmount=100, commissionAmount=10, convertedAt=NOW.isoformat(),
        clickedAt=(NOW - timedelta(seconds=30)).isoformat(), currency="VND", signatureValid=True)
    click = dict(common, eventId=str(uuid4()), clickId=click_id, trackingLinkId=str(uuid4()),
        clickedAt=conversion["clickedAt"])
    try:
        # Cố ý gửi chuyển đổi trước lượt nhấp được ghi nhận cho nó trên một topic khác.
        for topic, payload, key in ((conversion_topic, conversion, conversion_id), (click_topic, click, click_id)):
            producer.produce(topic, key=key, value=json.dumps(payload))
            assert producer.flush(10) == 0
            record = consume(topic)
            assert worker.process_message(topic, record.partition(), record.offset(), record.value().decode(), payload, producer)
        event_id = worker._result_id(conversion_topic, conversion, worker.to_evaluation_request(conversion_topic, conversion))
        frozen = event_database.freeze_event_request(event_id, worker.to_evaluation_request(conversion_topic, conversion))
        assert frozen.features["click_to_conversion_seconds"] == 30
        assert frozen.features["publisher_click_count_1h"] == 0
        assert build_model_features(frozen)["channel"] == "snapshot-source"
        first = consume(output_topic, conversion_id).value()
        event_database.prepare_replay(event_id)
        assert worker.process_message(conversion_topic, 0, 0, json.dumps(conversion), conversion, producer)
        # Kết quả đã lưu, kể cả evaluatedAt, giữ nguyên từng byte khi phát lại sau khi dữ liệu lịch sử thay đổi.
        output = Consumer({"bootstrap.servers": bootstrap, "group.id": prefix + "verify", "auto.offset.reset": "earliest"})
        consumers.append(output)
        output.subscribe([output_topic])
        values, deadline = [], monotonic() + 30
        while len(values) < 2 and monotonic() < deadline:
            record = output.poll(0.5)
            if record is not None and not record.error() and record.key().decode() == conversion_id:
                values.append(record.value())
        assert values == [first, first]
    finally:
        for consumer in consumers:
            consumer.close()
        for future in admin.delete_topics(topics).values():
            future.result(timeout=30)
