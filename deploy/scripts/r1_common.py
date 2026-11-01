"""Local staging release helpers. Never print credentials or raw HTTP bodies."""
import json
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "artifacts/r1"
KUBE = ["kubectl", "--kubeconfig", "artifacts/staging/kubeconfig"]
NS = "s2s-staging"

def run(argv, *, data=None, check=True, timeout=120):
    result = subprocess.run(argv, cwd=ROOT, input=data, capture_output=True, text=True, timeout=timeout)
    if check and result.returncode:
        raise RuntimeError(f"{argv[0]} {argv[1]} failed (exit {result.returncode}); {result.stderr[-300:]}")
    return result

def kube(*args, **kwargs):
    return run([*KUBE, *args], **kwargs)

def guard():
    if kube("config", "current-context").stdout.strip() != "kind-s2s-staging":
        raise RuntimeError("R1 operations require kind-s2s-staging")
    OUT.mkdir(parents=True, exist_ok=True)

def sql(db, statement):
    return kube("-n", NS, "exec", "-i", "deployment/postgres", "--", "psql", "-U", "postgres", "-d", db,
                "-At", "-v", "ON_ERROR_STOP=1", data=statement, timeout=180).stdout.strip()

def save(name, value):
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT/name).write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")
