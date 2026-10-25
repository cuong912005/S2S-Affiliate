"""Smoke-test a running Fraud image in isolated, in-memory trial mode."""
import json
import os
import sys
import time
import urllib.error
import urllib.request


def request(base_url, path, payload=None, token=None):
    data = json.dumps(payload).encode() if payload is not None else None
    headers = {"Content-Type": "application/json"} if data else {}
    if token:
        headers["Authorization"] = "Bearer " + token
    req = urllib.request.Request(
        base_url + path, data=data,
        headers=headers,
    )
    try:
        with urllib.request.urlopen(req, timeout=5) as response:
            return response.status, json.load(response)
    except urllib.error.HTTPError as error:
        return error.code, json.load(error)


def main():
    base_url = sys.argv[1].rstrip("/") if len(sys.argv) > 1 else "http://127.0.0.1:18080"
    deadline = time.monotonic() + 90
    while True:
        try:
            status, health = request(base_url, "/health")
            if status == 200 and health.get("status") == "ok":
                break
        except (urllib.error.URLError, TimeoutError, ConnectionError):
            pass
        if time.monotonic() >= deadline:
            raise SystemExit("Fraud API did not become healthy within 90 seconds")
        time.sleep(2)
    if health.get("mode") != "in-memory":
        raise SystemExit("This smoke test requires isolated in-memory mode")
    payload = {
        "objectType": "conversion",
        "objectId": "11111111-1111-1111-1111-111111111111",
        "campaignId": "22222222-2222-2222-2222-222222222222",
        "orderAmount": 60000000,
        "occurredAt": "2026-10-11T00:00:00Z",
    }
    status, _ = request(base_url, "/api/v1/fraud/evaluate", payload)
    if status != 401:
        raise SystemExit("Unauthenticated evaluation was not rejected with HTTP 401")
    token = os.getenv("FRAUD_BEARER_TOKEN")
    if not token:
        print(json.dumps({"health": "passed", "authentication": "passed", "evaluation": "not-run-no-token",
                          "validation": "not-run-no-token", "runtime_mode": health["mode"]}))
        return
    status, result = request(base_url, "/api/v1/fraud/evaluate", payload, token)
    if status != 200 or result.get("decision") != "Suspicious" or result.get("riskScore") != 70:
        raise SystemExit("High order amount evaluation did not match expected rule decision")
    payload["objectType"] = "invoice"
    status, _ = request(base_url, "/api/v1/fraud/evaluate", payload, token)
    if status != 422:
        raise SystemExit("Invalid object type was not rejected with HTTP 422")
    print(json.dumps({"health": "passed", "evaluation": "passed", "validation": "passed",
                      "runtime_mode": health["mode"], "model_loaded": False}))


if __name__ == "__main__":
    main()
