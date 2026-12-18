#!/usr/bin/env python3
"""Forced SSH command for CI. Only fixed, non-secret Kubernetes reads."""
import json
import re
import signal
import subprocess
import sys

signal.alarm(30)
requested = sys.stdin.readline(90).strip()
backup = requested.startswith("backup:")
if backup:
    requested = requested.removeprefix("backup:")
expected_revision = None
if not backup and ":" in requested:
    requested, expected_revision = requested.split(":", 1)
    if not re.fullmatch(r"[a-f0-9]{40}", expected_revision):
        sys.exit(2)
if not re.fullmatch(r"[a-f0-9]{40}", requested):
    print(json.dumps({"ready": False, "error": "invalid release SHA"}))
    sys.exit(2)
if backup:
    # Thao tác duy nhất được phép là tạo bản sao lưu mã hóa đã định sẵn trước mỗi lần phát hành,
    # với đường dẫn, lệnh shell và đối số cố định, độc lập với dữ liệu máy khách gửi.
    signal.alarm(360)
    result = subprocess.run(["/usr/bin/timeout", "330", "/opt/s2s/bootstrap/backup.sh"],
                            capture_output=True, text=True, timeout=340)
    print(json.dumps({"backup_ok": result.returncode == 0, "requested_sha": requested}))
    sys.exit(0 if result.returncode == 0 else 1)


def get(resource, namespace):
    result = subprocess.run(["k3s", "kubectl", "-n", namespace, "get", *resource, "-o", "json"],
                            capture_output=True, text=True, timeout=12)
    return json.loads(result.stdout) if result.returncode == 0 else {}


application = get(["application", "s2s-affiliate-vps"], "argocd").get("status", {})
deployments = get(["deployments"], "s2s-vps").get("items", [])
names = {"frontend", "gateway", "core-tracking-api", "core-postback-api", "core-management-api", "core-dashboard-api",
         "notification-api", "fraud-api", "core-report-worker", "core-import-worker", "core-export-worker",
         "core-reconciliation-worker", "fraud-worker"}
selected = [item for item in deployments if item["metadata"]["name"] in names]
not_ready = [item["metadata"]["name"] for item in selected
             if item.get("status", {}).get("availableReplicas", 0) < item["spec"]["replicas"]
             or item.get("status", {}).get("updatedReplicas", 0) != item["spec"]["replicas"]]
operation = application.get("operationState", {})
revision_matches = (not expected_revision or
                    application.get("sync", {}).get("revision") == expected_revision
                    and operation.get("syncResult", {}).get("revision") == expected_revision)
# Argo báo giá trị imageTag sau khi hợp nhất qua chú thích bản phát hành.
matching = all(item["metadata"].get("annotations", {}).get("s2s.application-sha") == requested for item in selected)
ready = (len(selected) == len(names) and not not_ready and matching and revision_matches
         and application.get("sync", {}).get("status") == "Synced"
         and application.get("health", {}).get("status") == "Healthy"
         and operation.get("phase") == "Succeeded")
print(json.dumps({"ready": ready, "requested_sha": requested,
                  "sync": application.get("sync", {}).get("status"), "health": application.get("health", {}).get("status"),
                  "phase": operation.get("phase"), "application_count": len(selected), "not_ready": not_ready,
                  "release_matches": matching, "revision_matches": revision_matches,
                  "terminal_failure": (not expected_revision or operation.get("syncResult", {}).get("revision") == expected_revision)
                  and operation.get("phase") in ("Failed", "Error")}))
