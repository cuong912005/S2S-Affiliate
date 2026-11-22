"""Read service errors while redacting all locally generated service secrets."""
import json
from pathlib import Path
import re
import subprocess

state = json.loads(Path("/opt/s2s/private/data-bootstrap.json").read_text())
findings = {}
for name in ("postgres", "kafka", "redis", "debezium-connect"):
    result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "logs", "deployment/" + name, "--tail=200"],
                            capture_output=True, text=True, timeout=30)
    lines = []
    for line in (result.stdout + result.stderr).splitlines():
        if not re.search(r"ERROR|Exception|SSLHandshake|Authentication failed|WARN", line, re.I):
            continue
        if re.search(r"jaas|password|secret|authorization", line, re.I):
            lines.append("Sensitive configuration diagnostic omitted")
            continue
        for value in state.values():
            line = line.replace(value, "[redacted]")
        lines.append(line[:700])
    findings[name] = lines[-20:]
print(json.dumps(findings))
