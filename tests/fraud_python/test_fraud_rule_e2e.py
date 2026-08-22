import os
import sys
from pathlib import Path

os.environ["LLM_ENABLED"] = "false"

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(REPOSITORY_ROOT / "src/Services/FraudPython/fraud-api/app"))

from fastapi.testclient import TestClient
from main import app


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
    assert response.json()["riskScore"] == 100
    assert set(response.json()["matchedRules"]) == {"Missing IP", "Missing User Agent", "High Order Amount"}


def test_fraud_rules_endpoint_returns_active_default_rules() -> None:
    client = TestClient(app)

    response = client.get("/api/v1/fraud/rules")

    assert response.status_code == 200
    assert len(response.json()) == 3
    assert all(rule["status"] == "Active" for rule in response.json())
