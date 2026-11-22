"""Install the CI-built object storage image without exposing its console."""
import json
from pathlib import Path
import re
import subprocess
import sys

sha = sys.argv[1] if len(sys.argv) > 1 else ""
if not re.fullmatch(r"[a-f0-9]{40}", sha) or not Path("/opt/s2s/bootstrap/managed-host").exists():
    raise SystemExit("A managed host and an exact platform image SHA are required")
namespace = "s2s-vps"
documents = [
    {"apiVersion": "v1", "kind": "PersistentVolumeClaim", "metadata": {"name": "minio-data", "namespace": namespace},
     "spec": {"accessModes": ["ReadWriteOnce"], "storageClassName": "local-path-retain",
              "resources": {"requests": {"storage": "3Gi"}}}},
    {"apiVersion": "v1", "kind": "Service", "metadata": {"name": "minio", "namespace": namespace},
     "spec": {"type": "ClusterIP", "selector": {"app": "minio"}, "ports": [{"port": 9000, "targetPort": 9000}]}},
    {"apiVersion": "apps/v1", "kind": "Deployment", "metadata": {"name": "minio", "namespace": namespace},
     "spec": {"replicas": 1, "strategy": {"type": "Recreate"}, "selector": {"matchLabels": {"app": "minio"}},
              "template": {"metadata": {"labels": {"app": "minio"}}, "spec": {
                  "automountServiceAccountToken": False, "imagePullSecrets": [{"name": "s2s-ghcr"}],
                  "securityContext": {"runAsNonRoot": True, "runAsUser": 10001, "runAsGroup": 10001,
                                      "fsGroup": 10001, "seccompProfile": {"type": "RuntimeDefault"}},
                  "containers": [{"name": "minio", "image": "ghcr.io/cuong912005/s2s/minio:" + sha,
                      "args": ["server", "/data", "--console-address", ":9001"],
                      "envFrom": [{"secretRef": {"name": "s2s-minio"}}],
                      "securityContext": {"allowPrivilegeEscalation": False, "capabilities": {"drop": ["ALL"]}},
                      "resources": {"requests": {"cpu": "50m", "memory": "128Mi"},
                                    "limits": {"cpu": "1", "memory": "512Mi"}},
                      "volumeMounts": [{"name": "data", "mountPath": "/data"}],
                      "startupProbe": {"httpGet": {"path": "/minio/health/ready", "port": 9000},
                                       "periodSeconds": 5, "failureThreshold": 60},
                      "readinessProbe": {"httpGet": {"path": "/minio/health/ready", "port": 9000}, "periodSeconds": 10}}],
                  "volumes": [{"name": "data", "persistentVolumeClaim": {"claimName": "minio-data"}}]}}}},
]
result = subprocess.run(["k3s", "kubectl", "apply", "--server-side", "--field-manager=s2s-vps-bootstrap", "-f", "-"],
                        input=json.dumps({"apiVersion": "v1", "kind": "List", "items": documents}),
                        capture_output=True, text=True, timeout=90)
print(json.dumps({"object_storage_applied": result.returncode == 0, "console_public": False}))
sys.exit(result.returncode)
