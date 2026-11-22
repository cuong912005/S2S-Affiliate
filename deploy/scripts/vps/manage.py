"""VPS setup transport. Credentials stay in process memory; output is opt-in.

The Windows credential is entered with save-root-credential.ps1. Never pass a
password on this command line or print the credential/private key.
"""
from __future__ import annotations

import argparse
import base64
import ctypes
import io
import json
import logging
import os
from pathlib import Path
import re
import shlex
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "artifacts/vps-runtime"))
HOST = "103.77.208.178"
REPOSITORY = "cuong912005/S2S-Affiliate"
PRIVATE = ROOT / "artifacts/vps-private"
REPORTS = ROOT / "artifacts/vps-status"


def github_credential():
    result = subprocess.run(
        ["git", "credential", "fill"], input="protocol=https\nhost=github.com\n\n",
        text=True, capture_output=True, cwd=ROOT,
        env={**os.environ, "GIT_TERMINAL_PROMPT": "0", "GCM_INTERACTIVE": "never"},
        timeout=45,
    )
    fields = dict(line.split("=", 1) for line in result.stdout.splitlines() if "=" in line)
    if result.returncode or not fields.get("password"):
        raise RuntimeError("GitHub credential unavailable")
    return fields


def github_api(path, *, data=None, method=None):
    fields = github_credential()
    request = urllib.request.Request(
        "https://api.github.com/" + path.lstrip("/"),
        data=json.dumps(data).encode() if data is not None else None,
        method=method,
        headers={"Authorization": "Bearer " + fields["password"],
                 "Accept": "application/vnd.github+json", "Content-Type": "application/json",
                 "User-Agent": "s2s-vps-setup", "X-GitHub-Api-Version": "2022-11-28"},
    )
    try:
        with urllib.request.urlopen(request, timeout=45) as response:
            body = response.read()
            return json.loads(body) if body else {}
    except urllib.error.HTTPError as exc:
        raise RuntimeError(f"GitHub API HTTP {exc.code}") from None


def root_password():
    path = PRIVATE / "root-credential.xml"
    if not path.exists():
        raise RuntimeError("Encrypted credential has not been entered")
    # Decode DPAPI directly, avoiding any console/codepage conversion of passwords.
    document = ET.parse(path)
    field = document.find(".//{http://schemas.microsoft.com/powershell/2004/04}SS[@N='Password']")
    if field is None or not field.text:
        raise RuntimeError("Encrypted password field missing")
    encrypted = bytes.fromhex(field.text)

    class Blob(ctypes.Structure):
        _fields_ = [("size", ctypes.c_ulong), ("data", ctypes.POINTER(ctypes.c_ubyte))]

    source = (ctypes.c_ubyte * len(encrypted)).from_buffer_copy(encrypted)
    input_blob = Blob(len(encrypted), source)
    output_blob = Blob()
    unprotect = ctypes.windll.crypt32.CryptUnprotectData
    unprotect.argtypes = [ctypes.POINTER(Blob), ctypes.c_void_p, ctypes.c_void_p,
                         ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong, ctypes.POINTER(Blob)]
    unprotect.restype = ctypes.c_int
    if not unprotect(ctypes.byref(input_blob), None, None, None, None, 0, ctypes.byref(output_blob)):
        raise RuntimeError("DPAPI credential unavailable to this Windows process")
    try:
        return ctypes.string_at(output_blob.data, output_blob.size).decode("utf-16-le")
    finally:
        ctypes.memset(output_blob.data, 0, output_blob.size)
        ctypes.windll.kernel32.LocalFree(ctypes.cast(output_blob.data, ctypes.c_void_p))


def connect(port=22, *, interactive=False, force_key=False):
    import paramiko
    logging.getLogger("paramiko").setLevel(logging.CRITICAL)
    client = paramiko.SSHClient()
    known = PRIVATE / "known_hosts"
    if known.exists():
        client.load_host_keys(str(known))

    class PinFirstHostKey(paramiko.MissingHostKeyPolicy):
        def missing_host_key(self, ssh, hostname, key):
            # TOFU for this user-specified IP only. Subsequent changes are refused.
            if hostname not in {HOST, f"[{HOST}]:{port}"}:
                raise RuntimeError("Unexpected SSH host")
            ssh.get_host_keys().add(hostname, key.get_name(), key)
            ssh.save_host_keys(str(known))

    client.set_missing_host_key_policy(PinFirstHostKey())
    key = PRIVATE / "id_ed25519"
    if interactive:
        password = root_password()
        transport = paramiko.Transport((HOST, port))
        transport.start_client(timeout=15)
        server_key = transport.get_remote_server_key()
        hostname = HOST if port == 22 else f"[{HOST}]:{port}"
        expected = client.get_host_keys().lookup(hostname)
        if not expected or expected.get(server_key.get_name()) != server_key:
            transport.close()
            raise RuntimeError("SSH host key is not pinned")

        def respond(title, instructions, prompts):
            if len(prompts) != 1 or prompts[0][1] or "password" not in prompts[0][0].lower():
                raise RuntimeError("Unexpected interactive SSH challenge")
            return [password]

        transport.auth_interactive("root", respond)
        client._transport = transport
        transport.set_keepalive(20)
        return client
    key_ready = key.exists() and ((PRIVATE / "key-installed").exists() or force_key)
    kwargs = {"key_filename": str(key)} if key_ready else {"password": root_password()}
    client.connect(HOST, port=port, username="root", timeout=15,
                   auth_timeout=20, banner_timeout=15, look_for_keys=False,
                   allow_agent=False, **kwargs)
    client.get_transport().set_keepalive(20)
    return client


def remote(client, command, *, data=None, timeout=900):
    channel = client.get_transport().open_session(timeout=15)
    channel.exec_command(command)
    if data is not None:
        payload = data.encode() if isinstance(data, str) else data
        channel.sendall(payload)
    channel.shutdown_write()
    stdout, stderr = bytearray(), bytearray()
    deadline = time.monotonic() + timeout
    while True:
        if channel.recv_ready():
            stdout.extend(channel.recv(65536))
        if channel.recv_stderr_ready():
            stderr.extend(channel.recv_stderr(65536))
        if channel.exit_status_ready() and not channel.recv_ready() and not channel.recv_stderr_ready():
            break
        if time.monotonic() > deadline:
            channel.close()
            raise TimeoutError("Remote operation timed out")
        time.sleep(0.05)
    return channel.recv_exit_status(), stdout.decode("utf-8", "replace"), stderr.decode("utf-8", "replace")


def inspect(client):
    code = (Path(__file__).parent / "preflight.py").read_text(encoding="utf-8")
    status, out, _ = remote(client, "python3 -", data=code, timeout=60)
    if status:
        raise RuntimeError(f"Read-only preflight failed ({status})")
    report = json.loads(out)
    REPORTS.mkdir(parents=True, exist_ok=True)
    (REPORTS / "preflight.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, ensure_ascii=True))


def prepare_key():
    from cryptography.hazmat.primitives import serialization
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
    key = PRIVATE / "id_ed25519"
    if not key.exists():
        private = Ed25519PrivateKey.generate()
        key.write_bytes(private.private_bytes(serialization.Encoding.PEM,
                                             serialization.PrivateFormat.OpenSSH,
                                             serialization.NoEncryption()))
        public = private.public_key().public_bytes(serialization.Encoding.OpenSSH,
                                                   serialization.PublicFormat.OpenSSH)
        key.with_suffix(".pub").write_bytes(public + b" s2s-vps-setup\n")
    return key.with_suffix(".pub").read_text().strip()


def install_key(client):
    public = prepare_key()
    status, _, _ = remote(client, "umask 077; mkdir -p /root/.ssh; chmod 700 /root/.ssh; "
                          "touch /root/.ssh/authorized_keys; chmod 600 /root/.ssh/authorized_keys; "
                          "key=$(cat); grep -qxF -- \"$key\" /root/.ssh/authorized_keys || "
                          "printf '%s\\n' \"$key\" >> /root/.ssh/authorized_keys", data=public)
    if status:
        raise RuntimeError("Could not install setup key")
    port = client.get_transport().getpeername()[1]
    verified = connect(port, force_key=True)
    try:
        status, out, _ = remote(verified, "id -u", timeout=15)
        if status or out.strip() != "0":
            raise RuntimeError("Setup key verification failed")
    finally:
        verified.close()
    (PRIVATE / "key-installed").write_text("verified\n", encoding="utf-8")
    print(json.dumps({"setup_key_installed": True, "password_emitted": False}))


def inspect_ci_log(run_id):
    import requests
    fields = github_credential()
    response = requests.get(f"https://api.github.com/repos/{REPOSITORY}/actions/runs/{run_id}/logs",
                            headers={"Authorization": "Bearer " + fields["password"],
                                     "Accept": "application/vnd.github+json"},
                            allow_redirects=False, timeout=45)
    if response.status_code != 302:
        raise RuntimeError(f"GitHub log download HTTP {response.status_code}")
    # Do not forward GitHub Authorization to the signed external download URL.
    response = requests.get(response.headers["Location"], timeout=90)
    response.raise_for_status()
    archive = zipfile.ZipFile(io.BytesIO(response.content))
    findings = []
    for name in archive.namelist():
        if name.endswith(".txt") and any(part in name for part in ("Run .NET", "Run integration")):
            lines = archive.read(name).decode("utf-8", "replace").splitlines()
            selected = set()
            for index, line in enumerate(lines):
                if re.search(r"  Failed [A-Z]|\[FAIL\]|Error Message:|Expected:|Actual:|error [A-Z]{2,}[0-9]+", line):
                    selected.update(range(max(0, index - 1), min(len(lines), index + 12)))
            findings.append({"step": name, "failures": [lines[index] for index in sorted(selected)][:200]})
    print(json.dumps({"run_id": run_id, "findings": findings}))


def bootstrap_registry(client):
    import requests
    fields = github_credential()
    username = fields.get("username") or REPOSITORY.split("/")[0]
    response = requests.get("https://ghcr.io/token",
                            params={"service": "ghcr.io", "scope": "repository:cuong912005/s2s/frontend:pull"},
                            auth=(username, fields["password"]), timeout=30)
    if response.status_code != 200 or not response.json().get("token"):
        raise RuntimeError("Existing credential cannot authenticate to GHCR")
    status, existing, _ = remote(client, "k3s kubectl -n s2s-vps get secret s2s-ghcr --ignore-not-found -o name")
    if status:
        raise RuntimeError("Could not check registry secret")
    if not existing.strip():
        auth = base64.b64encode((username + ":" + fields["password"]).encode()).decode()
        document = {"apiVersion": "v1", "kind": "Secret", "metadata": {"name": "s2s-ghcr", "namespace": "s2s-vps"},
                    "type": "kubernetes.io/dockerconfigjson",
                    "stringData": {".dockerconfigjson": json.dumps({"auths": {"ghcr.io": {"auth": auth}}})}}
        status, _, _ = remote(client, "k3s kubectl create -f -", data=json.dumps(document))
        if status:
            raise RuntimeError("Registry secret creation failed")
    print(json.dumps({"private_registry_authentication": True, "token_printed": False}))


def inspect_github(branch="main"):
    repo = github_api("repos/" + REPOSITORY)
    main = github_api("repos/" + REPOSITORY + "/git/ref/heads/" + urllib.parse.quote(branch, safe="/"))
    query = urllib.parse.urlencode({"branch": branch, "per_page": 4})
    runs = github_api("repos/" + REPOSITORY + "/actions/workflows/ci.yml/runs?" + query)
    report = {"repository": REPOSITORY, "default_branch": repo["default_branch"],
              "branch": branch, "branch_sha": main["object"]["sha"],
              "permissions": repo.get("permissions", {}), "private": repo["private"],
              "runs": [{k: run.get(k) for k in ("id", "head_sha", "status", "conclusion", "html_url")}
                       for run in runs.get("workflow_runs", [])]}
    if runs.get("workflow_runs"):
        latest = runs["workflow_runs"][0]
        jobs = github_api("repos/" + REPOSITORY + f"/actions/runs/{latest['id']}/jobs?per_page=100")
        report["latest_jobs"] = [{"name": job["name"], "conclusion": job["conclusion"],
                                  "failed_steps": [step["name"] for step in job.get("steps", [])
                                                   if step.get("conclusion") == "failure"]}
                                 for job in jobs.get("jobs", [])]
        checks = github_api("repos/" + REPOSITORY + f"/commits/{latest['head_sha']}/check-runs?per_page=100")
        report["failure_annotations"] = []
        for check in checks.get("check_runs", []):
            if check.get("conclusion") == "failure":
                notes = github_api("repos/" + REPOSITORY + f"/check-runs/{check['id']}/annotations?per_page=5")
                report["failure_annotations"].extend(
                    {"job": check["name"], "message": note.get("message", "")[:1500]}
                    for note in notes)
    REPORTS.mkdir(parents=True, exist_ok=True)
    (REPORTS / "github.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("inspect", "prepare-credential", "prepare-key", "install-key", "bootstrap-registry", "inspect-github", "inspect-ci-log", "run", "upload"))
    parser.add_argument("--port", type=int, default=22)
    parser.add_argument("--branch", default="main")
    parser.add_argument("--interactive", action="store_true")
    parser.add_argument("--run-id", type=int)
    parser.add_argument("--file", type=Path)
    parser.add_argument("--destination")
    parser.add_argument("--command")
    parser.add_argument("--public-output", action="store_true",
                        help="Only use for reviewed commands that cannot print secrets")
    parser.add_argument("--timeout", type=int, default=900)
    args = parser.parse_args()
    if args.action == "prepare-credential":
        result = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                                 str(Path(__file__).parent / "save-root-credential.ps1"), "-PrepareOnly"],
                                capture_output=True, text=True, timeout=30)
        print(json.dumps({"private_directory_verified": result.returncode == 0}))
        if result.returncode:
            raise SystemExit(result.returncode)
        return
    if args.action == "prepare-key":
        print(json.dumps({"public_key": prepare_key()}))
        return
    if args.action == "inspect-github":
        inspect_github(args.branch)
        return
    if args.action == "inspect-ci-log":
        if not args.run_id:
            raise RuntimeError("Run id is required")
        inspect_ci_log(args.run_id)
        return
    client = connect(args.port, interactive=args.interactive)
    try:
        if args.action == "inspect":
            inspect(client)
        elif args.action == "install-key":
            install_key(client)
        elif args.action == "bootstrap-registry":
            bootstrap_registry(client)
        elif args.action == "upload":
            if not args.file or not args.destination or not args.destination.startswith("/opt/s2s/"):
                raise RuntimeError("Uploads must specify a file and a destination inside /opt/s2s/")
            with client.open_sftp() as sftp:
                sftp.put(str(args.file.resolve()), args.destination)
                sftp.chmod(args.destination, 0o600)
            print(json.dumps({"uploaded": True}))
        else:
            command = args.command or "bash -se"
            data = args.file.read_bytes() if args.file else None
            status, out, err = remote(client, command, data=data, timeout=args.timeout)
            # Suppress all output by default; even errors may contain secrets.
            if args.public_output:
                print(out, end="")
                if err:
                    print(err, end="", file=sys.stderr)
            print(json.dumps({"remote_exit_code": status}))
            if status:
                raise SystemExit(status)
    finally:
        client.close()


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        # Exception messages from libraries are not safe to print with credentials.
        print(json.dumps({"error_type": type(error).__name__, "detail": "Operation failed; secret-bearing output suppressed"}))
        raise SystemExit(1) from None
