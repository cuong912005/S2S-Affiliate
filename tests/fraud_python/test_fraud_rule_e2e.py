import os
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from threading import Lock
from time import sleep
from uuid import uuid4

import pytest
from pydantic import ValidationError

os.environ["LLM_ENABLED"] = "false"

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/fraud-api"))

from fastapi.testclient import TestClient
from app.main import app
from fraud_shared.evaluator import FraudEvaluator
from fraud_shared.feature_engine import CompositeFeatureProvider, FeatureExtractor
from fraud_shared.models import FraudEvaluationRequest, FraudRuleSnapshot
from fraud_shared.repository import CachedRuleProvider
from fraud_shared.rule_engine import RuleEngine


def test_fraud_api_evaluates_core_rules_end_to_end(authenticated_fraud_client) -> None:
    client = authenticated_fraud_client
    payload = {
        "objectType": "conversion",
        "objectId": "11111111-1111-1111-1111-111111111111",
        "campaignId": "22222222-2222-2222-2222-222222222222",
        "orderAmount": 60_000_000,
        "occurredAt": "2026-08-22T10:00:00Z",
    }

    response = client.post("/api/v1/fraud/evaluate", json=payload)

    assert response.status_code == 200
    assert response.json()["decision"] == "Suspicious"
    assert response.json()["riskScore"] == 70
    assert response.json()["matchedRules"] == ["High Order Amount"]


def test_fraud_rules_endpoint_returns_active_default_rules(authenticated_fraud_client) -> None:
    client = authenticated_fraud_client

    response = client.get("/api/v1/fraud/rules")

    assert response.status_code == 200
    assert len(response.json()) == 3
    assert all(rule["status"] == "Active" for rule in response.json())


def test_fraud_api_rejects_unknown_object_type(authenticated_fraud_client) -> None:
    client = authenticated_fraud_client

    response = client.post(
        "/api/v1/fraud/evaluate",
        json={
            "objectType": "invoice",
            "objectId": "11111111-1111-1111-1111-111111111111",
            "occurredAt": "2026-08-22T10:00:00Z",
        },
    )

    assert response.status_code == 422


def test_conversion_does_not_match_click_only_missing_context_rules() -> None:
    request = FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        orderAmount=1_000_000,
        occurredAt="2026-08-22T10:00:00Z",
    )

    result = RuleEngine().evaluate(request)

    assert result.decision.value == "Valid"
    assert result.risk_score == 0
    assert result.matched_rules == []


def test_click_without_ip_and_user_agent_is_suspicious() -> None:
    request = FraudEvaluationRequest(
        objectType="Click",
        objectId=uuid4(),
        occurredAt="2026-08-22T10:00:00Z",
    )

    result = RuleEngine().evaluate(request)

    assert result.decision.value == "Suspicious"
    assert result.risk_score == 60
    assert set(result.matched_rules) == {"Missing IP", "Missing User Agent"}


def test_request_model_normalizes_type_and_blank_optional_context() -> None:
    request = FraudEvaluationRequest(
        objectType="  cLiCk ",
        objectId=uuid4(),
        ipAddress="  ",
        userAgent=" Mozilla/5.0 ",
        occurredAt="2026-08-22T10:00:00Z",
    )

    assert request.object_type == "Click"
    assert request.ip_address is None
    assert request.user_agent == "Mozilla/5.0"


@pytest.mark.parametrize("amount", [-1, float("inf"), float("nan")])
def test_request_model_rejects_invalid_order_amount(amount: float) -> None:
    with pytest.raises(ValidationError):
        FraudEvaluationRequest(
            objectType="Conversion",
            objectId=uuid4(),
            orderAmount=amount,
            occurredAt="2026-08-22T10:00:00Z",
        )


def test_disabled_and_malformed_rules_are_ignored_safely() -> None:
    rules = [
        FraudRuleSnapshot(
            ruleId=uuid4(),
            name="Disabled rule",
            conditionExpression="missing_ip",
            action="flag",
            riskScore=100,
            status="Disabled",
            priority=1,
        ),
        FraudRuleSnapshot(
            ruleId=uuid4(),
            name="Malformed amount",
            conditionExpression="amount_gt:not-a-number",
            action="flag",
            riskScore=100,
            status="Active",
            priority=2,
        ),
        FraudRuleSnapshot(
            ruleId=uuid4(),
            name="Malformed metadata",
            conditionExpression="metadata_equals:missing-value",
            action="flag",
            riskScore=100,
            status="Active",
            priority=3,
        ),
    ]
    request = FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        orderAmount=10_000_000,
        occurredAt="2026-08-22T10:00:00Z",
    )

    result = RuleEngine(rules).evaluate(request)

    assert result.decision.value == "Valid"
    assert result.risk_score == 0


def test_cached_provider_loads_database_rules_and_reuses_cache() -> None:
    database_rule = FraudRuleSnapshot(
        ruleId=uuid4(),
        name="Database amount rule",
        conditionExpression="amount_gt:1000",
        action="Review",
        riskScore=80,
        status="Active",
        priority=1,
    )

    class FakeRepository:
        def __init__(self) -> None:
            self.calls = 0

        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            self.calls += 1
            return [database_rule]

    repository = FakeRepository()
    provider = CachedRuleProvider(repository, ttl_seconds=60)

    assert provider() == [database_rule]
    assert provider() == [database_rule]
    assert repository.calls == 1


def test_cached_provider_respects_database_with_no_active_rules() -> None:
    class EmptyRepository:
        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            return []

    provider = CachedRuleProvider(EmptyRepository(), ttl_seconds=60)

    assert provider() == []


def test_cached_provider_only_refreshes_once_under_concurrent_load() -> None:
    database_rule = FraudRuleSnapshot(
        ruleId=uuid4(),
        name="Concurrent database rule",
        conditionExpression="missing_ip",
        action="Review",
        riskScore=60,
        status="Active",
        priority=1,
    )

    class SlowRepository:
        def __init__(self) -> None:
            self.calls = 0
            self.lock = Lock()

        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            with self.lock:
                self.calls += 1
            sleep(0.02)
            return [database_rule]

    repository = SlowRepository()
    provider = CachedRuleProvider(repository, ttl_seconds=60)

    with ThreadPoolExecutor(max_workers=8) as executor:
        results = list(executor.map(lambda _: provider(), range(16)))

    assert all(result is results[0] for result in results)
    assert repository.calls == 1


def test_cached_provider_can_disable_cache_for_deterministic_tests() -> None:
    class CountingRepository:
        def __init__(self) -> None:
            self.calls = 0

        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            self.calls += 1
            return []

    repository = CountingRepository()
    provider = CachedRuleProvider(repository, ttl_seconds=0)

    provider()
    provider()

    assert repository.calls == 2


def test_evaluator_reuses_engine_until_rule_snapshot_changes() -> None:
    snapshots = [[]]

    def provide_rules() -> list[FraudRuleSnapshot]:
        return snapshots[0]

    evaluator = FraudEvaluator(rule_provider=provide_rules)
    request = FraudEvaluationRequest(
        objectType="Click",
        objectId=uuid4(),
        ipAddress="127.0.0.1",
        userAgent="Mozilla/5.0",
        occurredAt="2026-08-22T10:00:00Z",
    )

    evaluator.evaluate(request)
    first_engine = evaluator._rule_engine
    evaluator.evaluate(request)

    assert evaluator._rule_engine is first_engine

    snapshots[0] = []
    evaluator.evaluate(request)

    assert evaluator._rule_engine is not first_engine


def test_cached_provider_keeps_last_known_rules_when_refresh_fails() -> None:
    database_rule = FraudRuleSnapshot(
        ruleId=uuid4(),
        name="Last known rule",
        conditionExpression="missing_ip",
        action="Review",
        riskScore=60,
        status="Active",
        priority=1,
    )

    class FailingRepository:
        def __init__(self) -> None:
            self.calls = 0

        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            self.calls += 1
            if self.calls > 1:
                raise RuntimeError("database unavailable")
            return [database_rule]

    provider = CachedRuleProvider(FailingRepository(), ttl_seconds=0)

    assert provider() == [database_rule]
    assert provider() == [database_rule]


def test_feature_extractor_combines_request_and_historical_features() -> None:
    class HistoricalProvider:
        def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, int | float]:
            assert request.object_type == "Conversion"
            return {"ip_conversion_count_5m": 8, "amount_vs_publisher_avg_30d": 3.5}

    request = FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        ipAddress="203.0.113.10",
        userAgent="Mozilla/5.0",
        orderAmount=3_500_000,
        occurredAt="2026-08-22T10:00:00Z",
        metadata={"deviceId": "device-1", "clickTimestamp": "2026-08-22T09:59:30Z"},
    )

    enriched = FeatureExtractor(HistoricalProvider()).enrich(request)

    assert enriched.features["has_device_id"] is True
    assert enriched.features["click_to_conversion_seconds"] == 30
    assert enriched.features["ip_conversion_count_5m"] == 8
    assert enriched.features["amount_vs_publisher_avg_30d"] == 3.5


def test_composite_feature_provider_degrades_when_redis_like_provider_fails() -> None:
    class DatabaseProvider:
        def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, int]:
            return {"ip_conversion_count_5m": 4}

    class FailingProvider:
        def load_behavior_features(self, request: FraudEvaluationRequest) -> dict[str, int]:
            raise ConnectionError("cache unavailable")

    request = FraudEvaluationRequest(
        objectType="Click",
        objectId=uuid4(),
        occurredAt="2026-08-22T10:00:00Z",
    )

    features = CompositeFeatureProvider([DatabaseProvider(), FailingProvider()]).load_behavior_features(request)

    assert features["ip_conversion_count_5m"] == 4


def test_json_rule_dsl_matches_composite_velocity_rule() -> None:
    rule = FraudRuleSnapshot(
        ruleId=uuid4(),
        name="Velocity and amount anomaly",
        conditionExpression='{"all":[{"field":"features.ip_conversion_count_5m","op":"gte","value":5},{"any":[{"field":"features.amount_vs_publisher_avg_30d","op":"gt","value":3},{"field":"orderAmount","op":"gt","value":50000000}]}]}',
        action="Review",
        riskScore=85,
        status="Active",
        priority=1,
        version=4,
    )
    request = FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        orderAmount=3_500_000,
        occurredAt="2026-08-22T10:00:00Z",
        features={"ip_conversion_count_5m": 7, "amount_vs_publisher_avg_30d": 3.2},
    )

    result = RuleEngine([rule]).evaluate(request)

    assert result.decision.value == "Suspicious"
    assert result.risk_score == 85
    assert result.reason_codes == [f"rule:{rule.rule_id}:v4"]


def test_json_rule_dsl_rejects_unsafe_field_path() -> None:
    rule = FraudRuleSnapshot(
        ruleId=uuid4(),
        name="Unsafe expression",
        conditionExpression='{"field":"features.__class__.__name__","op":"equals","value":"FraudEvaluationRequest"}',
        action="Review",
        riskScore=100,
        status="Active",
        priority=1,
    )
    request = FraudEvaluationRequest(
        objectType="Conversion",
        objectId=uuid4(),
        occurredAt="2026-08-22T10:00:00Z",
    )

    result = RuleEngine([rule]).evaluate(request)

    assert result.decision.value == "Valid"
    assert result.matched_rules == []


def test_cached_provider_invalidation_forces_reload() -> None:
    class CountingRepository:
        def __init__(self) -> None:
            self.calls = 0

        def load_active_rules(self) -> list[FraudRuleSnapshot]:
            self.calls += 1
            return []

    repository = CountingRepository()
    provider = CachedRuleProvider(repository, ttl_seconds=60)

    provider()
    provider.invalidate()
    provider()

    assert repository.calls == 2
