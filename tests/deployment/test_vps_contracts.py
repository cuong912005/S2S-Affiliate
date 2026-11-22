"""Check rendered VPS behavior rather than comparing implementation text."""
import os
from pathlib import Path
import shutil
import subprocess

import pytest
import yaml

ROOT = Path(__file__).resolve().parents[2]
HELM = os.environ.get("HELM_BIN") or shutil.which("helm")
if not HELM:
    local = ROOT / "artifacts/deploy-tools/helm/windows-amd64/helm.exe"
    HELM = str(local) if local.exists() else None


def render(*extra, expect_success=True):
    if not HELM:
        pytest.skip("Helm CLI is required for rendering")
    command = [HELM, "template", "s2s", str(ROOT / "deploy/helm/s2s-affiliate"),
               "--namespace", "s2s-vps", "-f", str(ROOT / "deploy/vps/values.yaml"),
               "--set-string", "imageTag=" + "a" * 40,
               "--set-string", "config.trackingBaseUrl=https://affiliate.test/tracking/click",
               "--set-string", "oauth.google.publicBaseUrl=https://affiliate.test",
               "--set-string", "oauth.google.frontendBaseUrl=https://affiliate.test", *extra]
    result = subprocess.run(command, capture_output=True, text=True, timeout=60)
    if not expect_success:
        assert result.returncode != 0
        return result.stderr
    assert result.returncode == 0, result.stderr
    return [document for document in yaml.safe_load_all(result.stdout) if document]


def test_vps_uses_single_replicas_ordered_rollout_and_retained_local_storage():
    documents = render()
    apps = [document for document in documents if document["kind"] == "Deployment"]
    assert len(apps) == 13
    assert {app["spec"]["replicas"] for app in apps} == {1}
    waves = [int(app["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"]) for app in apps]
    assert len(set(waves)) == len(apps)
    for app in apps:
        strategy = app["spec"]["strategy"]
        is_worker = app["spec"]["template"]["spec"]["containers"][0]["name"] == "worker"
        assert strategy["type"] == ("Recreate" if is_worker else "RollingUpdate")
        assert ("rollingUpdate" in strategy) != is_worker
    pvc = next(document for document in documents if document["kind"] == "PersistentVolumeClaim")
    assert pvc["spec"]["accessModes"] == ["ReadWriteOnce"]
    assert pvc["spec"]["storageClassName"] == "local-path-retain"
    consumers = [app for app in apps if any(volume.get("persistentVolumeClaim", {}).get("claimName") == "reconciliation-storage"
                 for volume in app["spec"]["template"]["spec"]["volumes"])]
    first_consumer_wave = min(int(app["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"]) for app in consumers)
    assert int(pvc["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"]) == first_consumer_wave
    assert all(document["spec"]["type"] == "ClusterIP" if "type" in document["spec"] else True
               for document in documents if document["kind"] == "Service")


def test_digest_selects_exact_workload_and_migration_artifacts():
    digest = "sha256:" + "b" * 64
    documents = render("--set-string", "imageDigests.gateway=" + digest,
                       "--set-string", "migration.imageDigest=" + digest)
    gateway = next(document for document in documents
                   if document["kind"] == "Deployment" and document["metadata"]["name"] == "gateway")
    assert gateway["spec"]["template"]["spec"]["containers"][0]["image"].endswith("/gateway@" + digest)
    jobs = [document for document in documents if document["kind"] == "Job" and document["metadata"]["name"] in ("business-migration", "fraud-migration")]
    assert len(jobs) == 2
    assert all(job["spec"]["template"]["spec"]["containers"][0]["image"].endswith("@" + digest)
               for job in jobs)


def test_production_guard_is_preserved_and_invalid_digest_is_rejected():
    assert "invalid image digest" in render("--set-string", "imageDigests.gateway=latest", expect_success=False)
    assert "requires Kafka SASL_SSL" in render("--set-string", "config.pythonKafkaSecurityProtocol=PLAINTEXT",
                                              expect_success=False)
    assert "production requires immutable" in render("--set-string", "imageTag=latest", expect_success=False)


def test_kafka_preparation_precedes_migrations_and_cdc_smoke_gates_sync_success():
    import re
    documents = render()
    jobs = {document["metadata"]["name"]: document for document in documents if document["kind"] == "Job"}
    assert jobs["vps-topics"]["metadata"]["annotations"]["argocd.argoproj.io/hook"] == "PreSync"
    topic_wave = int(jobs["vps-topics"]["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"])
    migration_wave = int(jobs["business-migration"]["metadata"]["annotations"]["argocd.argoproj.io/sync-wave"])
    assert topic_wave < migration_wave
    assert jobs["vps-smoke"]["metadata"]["annotations"]["argocd.argoproj.io/hook"] == "PostSync"
    assert not jobs["vps-smoke"]["spec"]["template"]["spec"]["automountServiceAccountToken"]
    values = yaml.safe_load((ROOT / "deploy/vps/values.yaml").read_text())
    topics = re.findall(r'public const string \w+ = "([^"]+)"',
                        (ROOT / "src/Shared/S2S.SharedKernel/Events/KafkaTopics.cs").read_text())
    assert set(topics) <= set(values["vpsChecks"]["topics"])
