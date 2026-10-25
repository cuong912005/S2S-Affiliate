"""Smoke the actual local deployment and save only non-secret evidence."""
from datetime import datetime, timezone
import json
from pathlib import Path
import re
import socket
import subprocess
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen
from uuid import UUID, uuid4

ROOT = Path(__file__).resolve().parents[2]
KUBE = ["kubectl", "--kubeconfig", "artifacts/staging/kubeconfig"]
OUT = ROOT / "artifacts/staging"
checks = {}


def kubectl(*args, input=None, check=True):
    result = subprocess.run([*KUBE, *args], cwd=ROOT, input=input, capture_output=True, text=True)
    if check and result.returncode:
        raise RuntimeError(result.stderr[-1000:])
    return result


def http(url, body=None):
    payload = json.dumps(body).encode() if body is not None else None
    request = Request(url, data=payload, headers={"Content-Type": "application/json"} if payload else {})
    try:
        with urlopen(request, timeout=10) as response:
            return response.status, response.read()
    except HTTPError as error:
        return error.code, error.read()


def main():
    if kubectl("config", "current-context").stdout.strip() != "kind-s2s-staging":
        raise SystemExit("Smoke writes are restricted to kind-s2s-staging")
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    forward = subprocess.Popen(
        [*KUBE, "-n", "s2s-staging", "port-forward", "--address", "127.0.0.1",
         "svc/fraud-api", f"{port}:80"], cwd=ROOT,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
    )
    try:
        for _ in range(40):
            try:
                if http(f"http://127.0.0.1:{port}/ready")[0] == 200:
                    break
            except OSError:
                pass
            time.sleep(0.25)
        checks["fraudReadiness"] = http(f"http://127.0.0.1:{port}/ready")[0] == 200
        status, html = http("http://127.0.0.1:18000/")
        checks["frontend"] = status == 200
        asset = re.search(r'src="([^"]+\.js)"', html.decode()).group(1)
        status, script = http("http://127.0.0.1:18000" + asset)
        checks["frontendAssets"] = status == 200 and b"localhost:8083" not in script
        status, login_body = http("http://127.0.0.1:18000/management/api/v1/auth/login",
                         {"email": "staging-probe@example.invalid", "password": "invalid-test-password"})
        checks["loginProxiedThroughGateway"] = status == 400 and json.loads(login_body).get("errorCode") == "invalid_login"
        object_id = str(uuid4())
        status, response = http(f"http://127.0.0.1:{port}/api/v1/fraud/evaluate", {
            "objectType": "Conversion", "objectId": object_id,
            "orderAmount": 100000, "occurredAt": datetime.now(timezone.utc).isoformat(),
        })
        checks["fraudEvaluation"] = status == 200 and "decision" in json.loads(response)
        result = kubectl("-n", "s2s-staging", "exec", "-i", "deployment/fraud-worker", "--", "python", "-",
                         input=(ROOT / "deploy/scripts/staging_kafka_probe.py").read_text())
        probe = json.loads(result.stdout.strip().splitlines()[-1])
        kafka_id = str(UUID(probe["objectId"]))
        checks["kafkaInputToFraudResult"] = probe["resultReceived"]
        stored = kubectl("-n", "s2s-staging", "exec", "deployment/postgres", "--",
                         "psql", "-U", "postgres", "-d", "s2s_fraud", "-Atc",
                         f"select count(*) from fraud_results where object_id in ('{object_id}','{kafka_id}')")
        checks["apiAndKafkaResultsPersisted"] = stored.stdout.strip() == "2"
        viewer = "--as=system:serviceaccount:s2s-ops:s2s-observer"
        checks["viewerCannotReadSecrets"] = kubectl("auth", "can-i", "get", "secrets", viewer,
                                                    "-n", "s2s-staging", check=False).stdout.strip() == "no"
        checks["viewerCannotDeletePods"] = kubectl("auth", "can-i", "delete", "pods", viewer,
                                                   "-n", "s2s-staging", check=False).stdout.strip() == "no"
        checks["viewerCanReadLogs"] = kubectl("auth", "can-i", "get", "pods/log", viewer,
                                              "-n", "s2s-staging").stdout.strip() == "yes"
        assert all(checks.values()), checks
    finally:
        forward.terminate()
        result = {"environment": "local-kind", "time": datetime.now(timezone.utc).isoformat(), "checks": checks}
        OUT.mkdir(parents=True, exist_ok=True)
        (OUT / "smoke-results.json").write_text(json.dumps(result, indent=2))
    print(json.dumps({"result": "passed", "checks": len(checks)}))


if __name__ == "__main__":
    main()
