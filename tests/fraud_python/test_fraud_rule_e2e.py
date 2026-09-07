import os
import sys
from pathlib import Path
from uuid import uuid4

os.environ["LLM_ENABLED"] = "false"

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/fraud-api/app"))

from fastapi.testclient import TestClient
from main import app
from fraud_shared.models import FraudEvaluationRequest, FraudRuleSnapshot
from fraud_shared.repository import CachedRuleProvider
from fraud_shared.rule_engine import RuleEngine


def test_fraud_api_evaluates_core_rules_end_to_end() -> None:
    client = TestClient(app)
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


def test_fraud_rules_endpoint_returns_active_default_rules() -> None:
    client = TestClient(app)

    response = client.get("/api/v1/fraud/rules")

    assert response.status_code == 200
    assert len(response.json()) == 3
    assert all(rule["status"] == "Active" for rule in response.json())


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
