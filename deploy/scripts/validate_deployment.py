"""Render real Helm charts and check deployment/security contracts offline."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

import yaml

ROOT = Path(__file__).resolve().parents[2]


def render(helm, *args, expect_success=True):
    result = subprocess.run([helm, "template", "verify", str(ROOT / "deploy/helm/s2s-affiliate"),
                             "-n", "s2s-staging", *args], capture_output=True, text=True)
    if not expect_success:
        assert result.returncode != 0, "Unsafe production values were accepted"
        return []
    if result.returncode:
        raise RuntimeError(result.stderr)
    return [doc for doc in yaml.safe_load_all(result.stdout) if doc]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--helm", default="helm")
    args = parser.parse_args()
    docs = render(args.helm, "-f", str(ROOT / "deploy/staging/values-local.yaml"))
    assert not any(doc["kind"] == "Secret" for doc in docs), "App chart must not own credential values"
    deployments = [doc for doc in docs if doc["kind"] == "Deployment"]
    assert len(deployments) == 13
    for doc in deployments:
        spec = doc["spec"]["template"]["spec"]
        assert spec["serviceAccountName"] == doc["metadata"]["name"]
        assert spec["automountServiceAccountToken"] is False
        assert spec["securityContext"]["runAsNonRoot"] is True
        for container in spec["containers"]:
            assert container["securityContext"]["allowPrivilegeEscalation"] is False
            assert container["securityContext"]["readOnlyRootFilesystem"] is True
            assert container["resources"]["requests"]["memory"]
    jobs = [doc for doc in docs if doc["kind"] == "Job"]
    assert {doc["metadata"]["name"] for doc in jobs} == {"business-migration", "fraud-migration"}
    for job in jobs:
        assert job["metadata"]["annotations"]["helm.sh/hook"] == "pre-install,pre-upgrade"
        assert job["metadata"]["annotations"]["argocd.argoproj.io/hook"] == "PreSync"
        container = job["spec"]["template"]["spec"]["containers"][0]
        assert "envFrom" not in container
        secret = next(env for env in container["env"] if env["name"] == "MIGRATOR_CONNECTION_STRING")
        assert secret["valueFrom"]["secretKeyRef"]["name"].endswith("-migration")
    config = next(doc["data"] for doc in docs if doc["kind"] == "ConfigMap")
    assert "KAFKA_BOOTSTRAP_SERVERS" in config and config["FRAUD_REQUIRE_DATABASE"] == "true"
    for sql in (ROOT / "deploy/migrations/fraud").glob("*.sql"):
        include = sql.read_text().strip().removeprefix("-- @include ")
        assert (sql.parent / include).is_file()
        assert "seed" not in include
    render(args.helm, "-f", str(ROOT / "deploy/helm/s2s-affiliate/values-production.yaml"),
           expect_success=False)
    production = (ROOT / "deploy/helm/s2s-affiliate/values-production.yaml").read_text()
    replacements = {
        "REPLACE_WITH_RELEASE_SHA": "a" * 40,
        "REPLACE_WITH_MSK_SCRAM_ENDPOINTS": "broker.example.test:9096",
        "REPLACE_WITH_API_DOMAIN": "api.example.test",
        "REPLACE_WITH_RAW_BUCKET": "test-raw",
        "REPLACE_WITH_ACM_CERTIFICATE_ARN": "arn:aws:acm:ap-southeast-1:111122223333:certificate/test",
    }
    for old, new in replacements.items():
        production = production.replace(old, new)
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "production.yaml"
        path.write_text(production)
        production_docs = render(args.helm, "-f", str(path))
    assert any(doc["kind"] == "Ingress" for doc in production_docs)
    print(json.dumps({"result": "passed", "deployments": len(deployments),
                      "migrationJobs": len(jobs), "productionPlaceholdersRejected": True}))


if __name__ == "__main__":
    main()
