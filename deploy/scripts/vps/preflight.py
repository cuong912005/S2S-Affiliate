"""Read-only host inspection. Does not enumerate environment, keys or secrets."""
import json
from pathlib import Path
import shutil
import socket
import subprocess


def command(*args):
    result = subprocess.run(args, capture_output=True, text=True, timeout=15)
    return result.stdout.strip()


os_release = dict(line.split("=", 1) for line in Path("/etc/os-release").read_text().splitlines() if "=" in line)
memory = dict((line.split(":", 1)[0], line.split(":", 1)[1].strip())
              for line in Path("/proc/meminfo").read_text().splitlines())
disk = shutil.disk_usage("/")
report = {
    "os": os_release.get("PRETTY_NAME", "").strip('"'),
    "architecture": command("uname", "-m"),
    "cpu_count": int(command("nproc")),
    "memory_total": memory["MemTotal"], "memory_available": memory["MemAvailable"],
    "swap_total": memory["SwapTotal"],
    "disk_root_gib": {"total": round(disk.total / 2**30, 2), "used": round(disk.used / 2**30, 2),
                      "free": round(disk.free / 2**30, 2)},
    "load": Path("/proc/loadavg").read_text().split()[:3],
    "services": {name: command("systemctl", "is-active", name)
                 for name in ("k3s", "docker", "nginx", "apache2", "ufw")},
    "listening_tcp": command("ss", "-H", "-lnt"),
    "reboot_required": Path("/var/run/reboot-required").exists(),
    "opt_s2s_exists": Path("/opt/s2s").exists(),
}
print(json.dumps(report))
