import json
import sys
from pathlib import Path

import httpx
import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/shared"))
sys.path.insert(0, str(ROOT / "src/Services/FraudPython/fraud-api"))


@pytest.fixture
def policy_backend(monkeypatch):
    """Stub only the remote trusted policy service; retain real API dependencies."""
    from app import authorization

    state = {
        "permissions": {"fraud-rules.read", "fraud-rules.create", "fraud-rules.update",
                        "fraud-rules.change-status", "fraud-rules.test", "fraud-models.read", "fraud-models.manage"},
        "status": None, "calls": [], "unavailable": False,
    }
    original_client = httpx.AsyncClient

    def respond(request):
        if state["unavailable"]:
            raise httpx.ConnectError("Test authorization outage", request=request)
        state["calls"].append(request)
        permission = json.loads(request.content)["permission"]
        status = state["status"] or (200 if permission in state["permissions"] else 403)
        return httpx.Response(status, json={"success": True, "data": {
            "userId": "10000000-0000-0000-0000-000000000001", "role": 1,
            "permissions": sorted(state["permissions"]),
        }})

    def client(**options):
        return original_client(transport=httpx.MockTransport(respond), **options)

    monkeypatch.setenv("AUTH_MANAGEMENT_URL", "http://authorization.invalid")
    monkeypatch.setattr(authorization.httpx, "AsyncClient", client)
    return state


@pytest.fixture
def authenticated_fraud_client(policy_backend):
    from fastapi.testclient import TestClient
    from app.main import app
    with TestClient(app, headers={"Authorization": "Bearer regression-token"}) as client:
        yield client
