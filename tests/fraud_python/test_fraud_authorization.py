from fastapi.routing import APIRoute
from fastapi.testclient import TestClient
import pytest

from app.authorization import Permission
from app.main import app


def test_every_business_endpoint_declares_a_permission():
    routes = [route for route in app.routes if isinstance(route, APIRoute) and route.path.startswith("/api/")]
    assert len(routes) == 19
    for route in routes:
        assert any(isinstance(dependency.dependency, Permission) for dependency in route.dependencies), route.path


@pytest.mark.parametrize("path", ["/api/v1/fraud/rules", "/api/v1/fraud/models", "/api/v1/fraud/reviews"])
def test_direct_service_without_bearer_is_unauthorized(path, policy_backend):
    response = TestClient(app).get(path, headers={"X-User-Role": "Admin", "X-Permissions": "*"})
    assert response.status_code == 401
    assert response.headers["www-authenticate"] == "Bearer"
    assert not policy_backend["calls"]


@pytest.mark.parametrize("status", [401, 403, 500, 302])
def test_invalid_revoked_or_denied_credentials_fail_closed(status, policy_backend):
    policy_backend["status"] = status
    response = TestClient(app).get("/api/v1/fraud/rules", headers={"Authorization": "Bearer regression-token"})
    assert response.status_code == (status if status in {401, 403} else 503)


def test_authorization_outage_never_falls_back_to_anonymous_access(policy_backend):
    policy_backend["unavailable"] = True
    response = TestClient(app).get("/api/v1/fraud/rules", headers={"Authorization": "Bearer regression-token"})
    assert response.status_code == 503


@pytest.mark.parametrize("method,path,permission", [
    ("POST", "/api/v1/fraud/rules", "fraud-rules.create"),
    ("PUT", "/api/v1/fraud/rules/10000000-0000-0000-0000-000000000002", "fraud-rules.update"),
    ("POST", "/api/v1/fraud/rules/10000000-0000-0000-0000-000000000002/publish", "fraud-rules.change-status"),
    ("POST", "/api/v1/fraud/models", "fraud-models.manage"),
])
def test_read_permission_does_not_allow_mutation(method, path, permission, policy_backend):
    policy_backend["permissions"] = {"fraud-rules.read", "fraud-models.read"}
    response = TestClient(app).request(method, path, json={}, headers={"Authorization": "Bearer regression-token"})
    assert response.status_code == 403
    request = policy_backend["calls"][-1]
    assert request.url == "http://authorization.invalid/api/v1/auth/authorize"
    import json
    assert json.loads(request.content)["permission"] == permission


def test_valid_authorization_forwards_bearer_to_central_policy(authenticated_fraud_client, policy_backend):
    response = authenticated_fraud_client.get("/api/v1/fraud/rules")
    assert response.status_code == 200
    assert policy_backend["calls"][-1].headers["authorization"] == "Bearer regression-token"


def test_probe_remains_available_without_authentication():
    assert TestClient(app).get("/health").status_code == 200
