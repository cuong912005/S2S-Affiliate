"""VPS setup transport. Credentials stay in process memory; output is opt-in.

The Windows credential is entered with save-root-credential.ps1. Never pass a
password on this command line or print the credential/private key.
"""
from __future__ import annotations

import argparse
import base64
import ctypes
import io
import hashlib
import json
import logging
import os
from pathlib import Path
import re
import shlex
import socket
import socketserver
import select
import ssl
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


def windows_dpapi(data, *, protect=False):
    class Blob(ctypes.Structure):
        _fields_ = [("size", ctypes.c_ulong), ("data", ctypes.POINTER(ctypes.c_ubyte))]

    source = (ctypes.c_ubyte * len(data)).from_buffer_copy(data)
    input_blob = Blob(len(data), source)
    output_blob = Blob()
    function = ctypes.windll.crypt32.CryptProtectData if protect else ctypes.windll.crypt32.CryptUnprotectData
    function.argtypes = [ctypes.POINTER(Blob), ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p,
                         ctypes.c_void_p, ctypes.c_ulong, ctypes.POINTER(Blob)]
    function.restype = ctypes.c_int
    if not function(ctypes.byref(input_blob), None, None, None, None, 1, ctypes.byref(output_blob)):
        raise RuntimeError("Windows credential encryption is unavailable to this process")
    try:
        return ctypes.string_at(output_blob.data, output_blob.size)
    finally:
        ctypes.memset(output_blob.data, 0, output_blob.size)
        ctypes.windll.kernel32.LocalFree(ctypes.cast(output_blob.data, ctypes.c_void_p))


def github_credential():
    if os.environ.get("GITHUB_TOKEN"):
        return {"username": os.environ.get("GITHUB_ACTOR", REPOSITORY.split("/")[0]),
                "password": os.environ["GITHUB_TOKEN"]}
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


def public_origin(value):
    parsed = urllib.parse.urlsplit(value)
    if (not parsed.hostname or parsed.username or parsed.password or parsed.query or parsed.fragment
        or parsed.path not in ("", "/") or parsed.scheme not in ("https", "http")
        or parsed.scheme == "http" and parsed.hostname not in ("127.0.0.1", "localhost", "::1")):
        raise RuntimeError("Public origin must be HTTPS, or HTTP on loopback")
    return value.rstrip("/")


def root_password(kind="root"):
    path = PRIVATE / (kind + "-credential.xml")
    if not path.exists():
        raise RuntimeError("Encrypted credential has not been entered")
    # Giải mã DPAPI trực tiếp để mật khẩu không bị chuyển đổi qua bảng mã của thiết bị đầu cuối.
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
            # Chỉ tin cậy ở lần kết nối đầu tiên (TOFU) với địa chỉ IP do người dùng chỉ định. Từ chối các thay đổi về sau.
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
    encrypted_key = PRIVATE / "id_ed25519.dpapi"
    key_ready = (key.exists() or encrypted_key.exists()) and ((PRIVATE / "key-installed").exists() or force_key)
    if key_ready and encrypted_key.exists():
        private = windows_dpapi(encrypted_key.read_bytes()).decode("utf-8")
        kwargs = {"pkey": paramiko.Ed25519Key.from_private_key(io.StringIO(private))}
    else:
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
    if not key.exists() and not (PRIVATE / "id_ed25519.dpapi").exists():
        private = Ed25519PrivateKey.generate()
        private_bytes = private.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.OpenSSH,
                                               serialization.NoEncryption())
        (PRIVATE / "id_ed25519.dpapi").write_bytes(windows_dpapi(private_bytes, protect=True))
        public = private.public_key().public_bytes(serialization.Encoding.OpenSSH,
                                                   serialization.PublicFormat.OpenSSH)
        key.with_suffix(".pub").write_bytes(public + b" s2s-vps-setup\n")
    return key.with_suffix(".pub").read_text().strip()


def secure_local_key():
    path = PRIVATE / "id_ed25519"
    encrypted = PRIVATE / "id_ed25519.dpapi"
    if path.exists():
        plain = path.read_bytes()
        payload = windows_dpapi(plain, protect=True)
        if windows_dpapi(payload) != plain:
            raise RuntimeError("Local key encryption verification failed")
        encrypted.write_bytes(payload)
        verified = connect(force_key=True)
        verified.close()
        path.unlink()
    print(json.dumps({"local_ssh_key_dpapi_encrypted": encrypted.exists(), "plaintext_key_exists": path.exists()}))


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
    # Bỏ tiêu đề Authorization của GitHub khi gọi URL tải xuống có chữ ký trên máy chủ bên ngoài.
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
    fields = registry_credential()
    username = fields.get("username") or REPOSITORY.split("/")[0]
    response = requests.get("https://ghcr.io/token",
                            params={"service": "ghcr.io", "scope": "repository:cuong912005/s2s/frontend:pull"},
                            auth=(username, fields["password"]), timeout=30)
    if response.status_code != 200 or not response.json().get("token"):
        raise RuntimeError("Existing credential cannot authenticate to GHCR")
    status, existing, _ = remote(client, "k3s kubectl -n s2s-vps get secret s2s-ghcr --ignore-not-found -o name")
    if status:
        raise RuntimeError("Could not check registry secret")
    if not existing.strip() or (PRIVATE / "ghcr-credential.xml").exists():
        auth = base64.b64encode((username + ":" + fields["password"]).encode()).decode()
        document = {"apiVersion": "v1", "kind": "Secret", "metadata": {"name": "s2s-ghcr", "namespace": "s2s-vps"},
                    "type": "kubernetes.io/dockerconfigjson",
                    "data": {".dockerconfigjson": base64.b64encode(json.dumps({"auths": {"ghcr.io": {"auth": auth}}}).encode()).decode()}}
        status, _, _ = remote(client, "k3s kubectl apply --server-side --force-conflicts --field-manager=s2s-vps-credentials -f -", data=json.dumps(document))
        if status:
            raise RuntimeError("Registry secret creation failed")
    print(json.dumps({"private_registry_authentication": True, "token_printed": False}))


def registry_credential():
    if (PRIVATE / "ghcr-credential.xml").exists():
        return {"username": REPOSITORY.split("/")[0], "password": root_password("ghcr")}
    return github_credential()


def inspect_registry_access():
    import requests
    fields = github_credential()
    response = requests.get("https://api.github.com/repos/" + REPOSITORY,
                            headers={"Authorization": "Bearer " + fields["password"]}, timeout=30)
    kind = "classic PAT" if fields["password"].startswith("ghp_") else "OAuth or other GitHub credential"
    print(json.dumps({"credential_type": kind, "github_oauth_scopes": response.headers.get("X-OAuth-Scopes", ""),
                      "repository_api_status": response.status_code,
                      "dedicated_ghcr_credential_present": (PRIVATE / "ghcr-credential.xml").exists()}))


def bootstrap_git_access(client):
    from cryptography.hazmat.primitives import serialization
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
    status, existing, _ = remote(client, "k3s kubectl -n argocd get secret s2s-vps-repository --ignore-not-found -o name")
    if status:
        raise RuntimeError("Could not inspect Argo repository credential")
    if not existing.strip():
        key = Ed25519PrivateKey.generate()
        public = key.public_key().public_bytes(serialization.Encoding.OpenSSH, serialization.PublicFormat.OpenSSH).decode()
        private = key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.OpenSSH,
                                    serialization.NoEncryption()).decode()
        created = github_api("repos/" + REPOSITORY + "/keys",
                             data={"title": "s2s-vps-argocd", "key": public, "read_only": True})
        document = {"apiVersion": "v1", "kind": "Secret", "metadata": {"name": "s2s-vps-repository", "namespace": "argocd",
                    "labels": {"argocd.argoproj.io/secret-type": "repository"}}, "type": "Opaque",
                    "stringData": {"type": "git", "url": "ssh://git@github.com/" + REPOSITORY + ".git",
                                   "sshPrivateKey": private}}
        status, _, _ = remote(client, "k3s kubectl create -f -", data=json.dumps(document))
        if status:
            github_api("repos/" + REPOSITORY + f"/keys/{created['id']}", method="DELETE")
            raise RuntimeError("Could not install Argo read-only repository credential")
    print(json.dumps({"argo_read_only_repository_access": True, "private_key_printed": False}))


def promote_release(client, sha, branch):
    import requests
    import yaml
    if not re.fullmatch(r"[a-f0-9]{40}", sha or ""):
        raise RuntimeError("An exact release SHA is required")
    query = urllib.parse.urlencode({"branch": branch, "head_sha": sha, "per_page": 5})
    runs = github_api(f"repos/{REPOSITORY}/actions/workflows/ci.yml/runs?{query}")["workflow_runs"]
    if not any(run["head_sha"] == sha and run["conclusion"] == "success" for run in runs):
        raise RuntimeError("The exact release has not passed the complete CI workflow")
    chart = Path("deploy/helm/s2s-affiliate")
    result = subprocess.run(["git", "ls-tree", "-r", "--name-only", sha, str(chart).replace("\\", "/"), "deploy/vps/values.yaml"],
                            cwd=ROOT, capture_output=True, text=True, check=True)
    files = {}
    for name in result.stdout.splitlines():
        files[name] = subprocess.run(["git", "show", sha + ":" + name], cwd=ROOT,
                                     capture_output=True, check=True).stdout.decode("utf-8")
    defaults = yaml.safe_load(files["deploy/helm/s2s-affiliate/values.yaml"])
    origin = os.environ.get("VPS_PUBLIC_ORIGIN")
    if not origin:
        try:
            origin = github_api(f"repos/{REPOSITORY}/actions/variables/VPS_PUBLIC_ORIGIN")["value"]
        except RuntimeError as error:
            if str(error) != "GitHub API HTTP 404":
                raise
            origin = "http://127.0.0.1:18000"
    origin = public_origin(origin)
    fields = registry_credential()
    username = fields.get("username") or REPOSITORY.split("/")[0]
    names = [*defaults["workloads"], "business-migration"]
    digests = {}
    for name in names:
        repository = "cuong912005/s2s/" + name
        response = requests.get("https://ghcr.io/token", auth=(username, fields["password"]), timeout=30,
                                params={"service": "ghcr.io", "scope": "repository:" + repository + ":pull"})
        response.raise_for_status()
        token = response.json()["token"]
        response = requests.get(f"https://ghcr.io/v2/{repository}/manifests/{sha}", timeout=30,
                                headers={"Authorization": "Bearer " + token,
                                         "Accept": "application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json"})
        response.raise_for_status()
        digest = response.headers.get("Docker-Content-Digest", "")
        if not re.fullmatch(r"sha256:[a-f0-9]{64}", digest):
            raise RuntimeError("Registry did not return an immutable image digest")
        digests[name] = digest
    release = {"imageRegistry": "ghcr.io/cuong912005", "imageTag": sha,
               "imageTags": {name: sha for name in defaults["workloads"]},
               "imageDigests": {name: digests[name] for name in defaults["workloads"]},
               "migration": {"imageTag": sha, "imageDigest": digests["business-migration"]},
               "config": {"trackingBaseUrl": origin + "/tracking/click"},
               "oauth": {"google": {"publicBaseUrl": origin, "frontendBaseUrl": origin}}}
    files["deploy/helm/s2s-affiliate/values-gitops.yaml"] = yaml.safe_dump(release, sort_keys=False)
    manifest = {"applicationSha": sha, "imageDigests": digests, "publicOrigin": origin,
                "access": "public HTTPS" if origin.startswith("https://") else "encrypted SSH tunnel"}
    files["deploy/helm/s2s-affiliate/release-manifest.json"] = json.dumps(manifest, indent=2) + "\n"
    try:
        current = github_api(f"repos/{REPOSITORY}/git/ref/heads/gitops-vps")["object"]["sha"]
    except RuntimeError as error:
        if str(error) != "GitHub API HTTP 404":
            raise
        current = None
    tree_args = {"tree": [{"path": name, "mode": "100644", "type": "blob", "content": content}
                           for name, content in files.items()]}
    if current:
        tree_args["base_tree"] = github_api(f"repos/{REPOSITORY}/git/commits/{current}")["tree"]["sha"]
        old_tree = github_api(f"repos/{REPOSITORY}/git/trees/{tree_args['base_tree']}?recursive=1")
        for entry in old_tree["tree"]:
            name = entry["path"]
            if entry["type"] == "blob" and name.startswith("deploy/helm/s2s-affiliate/") and name not in files:
                tree_args["tree"].append({"path": name, "mode": "100644", "type": "blob", "sha": None})
    tree = github_api(f"repos/{REPOSITORY}/git/trees", data=tree_args)
    commit = github_api(f"repos/{REPOSITORY}/git/commits", data={"message": "chore(vps): promote tested release " + sha,
                         "tree": tree["sha"], "parents": [current] if current else []})
    if current:
        github_api(f"repos/{REPOSITORY}/git/refs/heads/gitops-vps", data={"sha": commit["sha"], "force": False}, method="PATCH")
    else:
        github_api(f"repos/{REPOSITORY}/git/refs", data={"ref": "refs/heads/gitops-vps", "sha": commit["sha"]})
    if client is not None:
        documents = list(yaml.safe_load_all((ROOT / "deploy/argocd/s2s-affiliate-vps.yaml").read_text(encoding="utf-8")))
        status, _, _ = remote(client, "k3s kubectl apply -f -", data=json.dumps({"apiVersion": "v1", "kind": "List", "items": documents}))
        if status:
            raise RuntimeError("Argo Application could not be applied")
    REPORTS.mkdir(parents=True, exist_ok=True)
    (REPORTS / "release-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"promoted_sha": sha, "pinned_image_count": len(digests), "gitops_commit": commit["sha"]}))


def bootstrap_backup(client):
    status, _, _ = remote(client, "DEBIAN_FRONTEND=noninteractive apt-get install -y -qq age", timeout=180)
    if status:
        raise RuntimeError("Backup encryption tool installation failed")
    identity_path = PRIVATE / "backup-identity.dpapi"
    if not identity_path.exists():
        status, _, _ = remote(client, "umask 077; age-keygen -o /opt/s2s/private/backup-identity.tmp")
        if status:
            raise RuntimeError("Backup identity generation failed")
        with client.open_sftp() as sftp:
            with sftp.open("/opt/s2s/private/backup-identity.tmp", "rb") as file:
                identity = file.read()
        payload = windows_dpapi(identity, protect=True)
        if windows_dpapi(payload) != identity:
            raise RuntimeError("Backup identity encryption verification failed")
        identity_path.write_bytes(payload)
        with client.open_sftp() as sftp:
            sftp.remove("/opt/s2s/private/backup-identity.tmp")
    identity = windows_dpapi(identity_path.read_bytes()).decode()
    match = re.search(r"^# public key: (age1[a-z0-9]+)$", identity, re.M)
    if not match:
        raise RuntimeError("Backup public recipient missing")
    with client.open_sftp() as sftp:
        with sftp.open("/opt/s2s/bootstrap/backup-recipient.txt", "w") as file:
            file.write(match[1] + "\n")
        sftp.chmod("/opt/s2s/bootstrap/backup-recipient.txt", 0o600)
        sftp.put(str(Path(__file__).parent / "backup.sh"), "/opt/s2s/bootstrap/backup.sh")
        sftp.chmod("/opt/s2s/bootstrap/backup.sh", 0o700)
        service = "[Unit]\nDescription=S2S encrypted database backup\nAfter=k3s.service\n[Service]\nType=oneshot\nUMask=0077\nExecStart=/opt/s2s/bootstrap/backup.sh\n"
        timer = "[Unit]\nDescription=S2S daily backup\n[Timer]\nOnCalendar=*-*-* 20:00:00 UTC\nPersistent=true\n[Install]\nWantedBy=timers.target\n"
        for name, content in (("s2s-backup.service", service), ("s2s-backup.timer", timer)):
            with sftp.open("/etc/systemd/system/" + name, "w") as file:
                file.write(content)
    status, _, _ = remote(client, "systemctl daemon-reload; systemctl enable --now s2s-backup.timer")
    if status:
        raise RuntimeError("Backup timer activation failed")
    print(json.dumps({"daily_encrypted_database_backup_configured": True,
                      "decryption_identity_location": "Windows DPAPI outside the VPS", "object_file_kafka_backup_complete": False}))


def bootstrap_verifier(client):
    from cryptography.hazmat.primitives import serialization
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
    from nacl.public import PublicKey, SealedBox
    status, _, _ = remote(client,
        "test -f /opt/s2s/bootstrap/verifier-managed || ! id s2s-verify >/dev/null 2>&1; "
        "test $? -eq 0 || exit 20; "
        "id s2s-verify >/dev/null 2>&1 || useradd --system --home-dir /var/lib/s2s-verify --shell /bin/sh s2s-verify; "
        "usermod -p '*' s2s-verify; install -d -m 0755 -o root -g root /var/lib/s2s-verify/.ssh")
    if status:
        raise RuntimeError("Cannot prepare restricted CI account")
    key = Ed25519PrivateKey.generate()
    public = key.public_key().public_bytes(serialization.Encoding.OpenSSH, serialization.PublicFormat.OpenSSH).decode()
    private = key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.OpenSSH, serialization.NoEncryption())
    with client.open_sftp() as sftp:
        sftp.put(str(Path(__file__).parent / "release-status.py"), "/usr/local/sbin/s2s-release-status")
        sftp.chmod("/usr/local/sbin/s2s-release-status", 0o755)
        with sftp.open("/var/lib/s2s-verify/.ssh/authorized_keys", "w") as file:
            file.write('restrict,command="sudo -n /usr/local/sbin/s2s-release-status" ' + public + " s2s-ci-verify\n")
        sftp.chmod("/var/lib/s2s-verify/.ssh/authorized_keys", 0o644)
        with sftp.open("/etc/sudoers.d/s2s-verify", "w") as file:
            file.write('s2s-verify ALL=(root) NOPASSWD: /usr/local/sbin/s2s-release-status ""\n')
        sftp.chmod("/etc/sudoers.d/s2s-verify", 0o440)
    status, _, _ = remote(client, "visudo -cf /etc/sudoers.d/s2s-verify >/dev/null && touch /opt/s2s/bootstrap/verifier-managed")
    if status:
        raise RuntimeError("Restricted CI command validation failed")
    # Xác minh cơ chế xác thực bằng lệnh SSH bắt buộc trước khi đưa khóa riêng lên GitHub Actions.
    import paramiko
    verifier = paramiko.SSHClient()
    verifier.load_host_keys(str(PRIVATE / "known_hosts"))
    verifier.connect(HOST, username="s2s-verify", pkey=paramiko.Ed25519Key.from_private_key(io.StringIO(private.decode())),
                     look_for_keys=False, allow_agent=False, timeout=15)
    try:
        status, out, _ = remote(verifier, "ignored-command", data="a" * 40 + "\n", timeout=40)
        if status or "ready" not in json.loads(out):
            raise RuntimeError("Restricted CI key verification failed")
    finally:
        verifier.close()
    public_key = github_api(f"repos/{REPOSITORY}/actions/secrets/public-key")
    ciphertext = SealedBox(PublicKey(base64.b64decode(public_key["key"]))).encrypt(private)
    github_api(f"repos/{REPOSITORY}/actions/secrets/VPS_VERIFY_SSH_KEY",
               data={"encrypted_value": base64.b64encode(ciphertext).decode(), "key_id": public_key["key_id"]}, method="PUT")
    values = {"VPS_HOST": HOST, "VPS_VERIFY_USER": "s2s-verify",
              "VPS_SSH_KNOWN_HOSTS": (PRIVATE / "known_hosts").read_text(), "VPS_DEPLOY_ENABLED": "false"}
    for name, value in values.items():
        try:
            github_api(f"repos/{REPOSITORY}/actions/variables/{name}")
            github_api(f"repos/{REPOSITORY}/actions/variables/{name}", data={"name": name, "value": value}, method="PATCH")
        except RuntimeError as error:
            if str(error) != "GitHub API HTTP 404":
                raise
            github_api(f"repos/{REPOSITORY}/actions/variables", data={"name": name, "value": value})
    print(json.dumps({"restricted_ci_verifier_configured": True, "root_key_in_actions": False, "automatic_deploy_enabled": False}))


def open_tunnel(client):
    transport = client.get_transport()

    class Handler(socketserver.BaseRequestHandler):
        def handle(self):
            channel = transport.open_channel("direct-tcpip", ("127.0.0.1", 18000), self.client_address)
            try:
                while True:
                    readable, _, _ = select.select([self.request, channel], [], [], 60)
                    for source in readable:
                        data = source.recv(65536)
                        if not data:
                            return
                        (channel if source is self.request else self.request).sendall(data)
            finally:
                channel.close()

    class Server(socketserver.ThreadingTCPServer):
        allow_reuse_address = True
        daemon_threads = True

    with Server(("127.0.0.1", 18000), Handler) as server:
        print(json.dumps({"local_url": "http://127.0.0.1:18000", "transport": "encrypted SSH"}), flush=True)
        server.serve_forever()


def configure_web_forward(client):
    unit = ("[Unit]\nDescription=S2S private web port forward\nAfter=k3s.service\n"
            "[Service]\nExecStart=/usr/local/bin/k3s kubectl -n s2s-vps port-forward --address 127.0.0.1 svc/frontend 18000:80\n"
            "Restart=always\nRestartSec=3\n[Install]\nWantedBy=multi-user.target\n")
    with client.open_sftp() as sftp:
        with sftp.open("/etc/systemd/system/s2s-web-forward.service", "w") as file:
            file.write(unit)
    status, _, _ = remote(client, "systemctl daemon-reload; systemctl enable --now s2s-web-forward.service")
    if status:
        raise RuntimeError("Private web forwarding could not start")
    print(json.dumps({"private_web_forward_configured": True, "public_login_enabled": False}))


def fetch_admin(client):
    with client.open_sftp() as sftp:
        with sftp.open("/opt/s2s/private/application-admin.json", "rb") as file:
            account = file.read()
    payload = windows_dpapi(account, protect=True)
    if windows_dpapi(payload) != account:
        raise RuntimeError("Operator credential encryption verification failed")
    (PRIVATE / "application-admin.dpapi").write_bytes(payload)
    print(json.dumps({"operator_credential_saved": True, "password_printed": False}))


def backup_and_verify(client):
    status, _, _ = remote(client, "/opt/s2s/bootstrap/backup.sh", timeout=360)
    if status:
        raise RuntimeError("Encrypted backup failed")
    output = ROOT / "artifacts/vps-backups"
    output.mkdir(parents=True, exist_ok=True)
    with client.open_sftp() as sftp:
        names = sorted(name for name in sftp.listdir("/opt/s2s/backups")
                       if re.fullmatch(r"s2s-[0-9]{8}T[0-9]{6}Z\.tar\.gz\.age", name))
        if not names:
            raise RuntimeError("No encrypted backup produced")
        name = names[-1]
        with sftp.open("/opt/s2s/backups/" + name + ".sha256", "r") as file:
            expected = file.read().decode().split()[0]
        destination = output / name
        sftp.get("/opt/s2s/backups/" + name, str(destination))
    digest = hashlib.sha256(destination.read_bytes()).hexdigest()
    if digest != expected:
        raise RuntimeError("Downloaded backup checksum differs")
    identity = windows_dpapi((PRIVATE / "backup-identity.dpapi").read_bytes())
    import secrets
    temporary = "/opt/s2s/private/restore-" + secrets.token_hex(6) + ".tar.gz"
    try:
        command = "umask 077; age -d -i /dev/stdin -o " + shlex.quote(temporary) + " " + shlex.quote("/opt/s2s/backups/" + name)
        status, _, _ = remote(client, command, data=identity, timeout=120)
        if status:
            raise RuntimeError("Backup decryption verification failed")
        code = (Path(__file__).parent / "restore-check.py").read_text(encoding="utf-8")
        status, out, _ = remote(client, "python3 - " + shlex.quote(temporary), data=code, timeout=360)
        if status:
            raise RuntimeError("Isolated database restore failed")
        restored = json.loads(out)
        report = {"off_vps_copy_verified": True, "encrypted_archive": name, "sha256": digest,
                  "local_backup_directory": "artifacts/vps-backups", **restored}
        REPORTS.mkdir(parents=True, exist_ok=True)
        (REPORTS / "backup-restore.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(json.dumps(report))
    finally:
        with client.open_sftp() as sftp:
            try:
                sftp.remove(temporary)
            except FileNotFoundError:
                pass


def bootstrap_topics(client):
    import yaml
    topics = yaml.safe_load((ROOT / "deploy/vps/values.yaml").read_text())["vpsChecks"]["topics"]
    code = "import os\nos.environ['RELEASE_TOPICS']=" + repr(json.dumps(topics)) + "\n"
    code += (ROOT / "deploy/helm/s2s-affiliate/files/vps-topics.py").read_text()
    status, out, err = remote(client, "k3s kubectl -n s2s-vps exec -i deployment/fraud-worker -- python -", data=code, timeout=90)
    if status:
        with client.open_sftp() as sftp:
            with sftp.open("/opt/s2s/private/data-bootstrap.json", "r") as file:
                state = json.loads(file.read())
        for value in state.values(): err = err.replace(value, "[redacted]")
        print(json.dumps({"topic_diagnostic": out[-1000:], "sanitized_error": err[-1400:]}))
        raise RuntimeError("Kafka topic contract bootstrap failed")
    print(out, end="")


def http_smoke(origin="http://127.0.0.1:18000"):
    import requests
    origin = public_origin(origin)
    response = requests.get(origin + "/", timeout=15)
    asset = re.search(r'src="([^"]+\.js)"', response.text)
    checks = {"frontend": response.status_code == 200,
              "asset": bool(asset) and requests.get(origin + asset[1], timeout=15).status_code == 200,
              "captcha": requests.get(origin + "/management/api/v1/auth/captcha", timeout=15).status_code == 200,
              "anonymous_rejected": requests.get(origin + "/management/api/v1/auth/me", timeout=15).status_code == 401}
    print(json.dumps(checks))
    if not all(checks.values()):
        raise RuntimeError("HTTP smoke failed")


def check_public_health(origin):
    origin = public_origin(origin)
    parsed = urllib.parse.urlsplit(origin)
    if parsed.scheme != "https":
        raise RuntimeError("Public health check requires HTTPS")
    http_smoke(origin)
    with socket.create_connection((parsed.hostname, parsed.port or 443), timeout=15) as connection:
        with ssl.create_default_context().wrap_socket(connection, server_hostname=parsed.hostname) as tls:
            certificate = tls.getpeercert()
    hours = (ssl.cert_time_to_seconds(certificate["notAfter"]) - time.time()) / 3600
    print(json.dumps({"public_https": True, "certificate_hours_remaining": round(hours, 1)}))
    if hours < 24:
        raise RuntimeError("Certificate renewal needs attention: less than 24 hours remain")


def fetch_captcha(origin="http://127.0.0.1:18000"):
    import requests
    origin = public_origin(origin)
    response = requests.get(origin + "/management/api/v1/auth/captcha", timeout=15)
    response.raise_for_status()
    data = response.json()["data"]
    REPORTS.mkdir(parents=True, exist_ok=True)
    (REPORTS / "captcha-state.json").write_text(json.dumps({"captchaId": data["captchaId"], "origin": origin}), encoding="utf-8")
    (REPORTS / "captcha.png").write_bytes(base64.b64decode(data["imageDataUrl"].split(",", 1)[1]))
    print(json.dumps({"captcha_image": str(REPORTS / "captcha.png")}))


def login_check(answer):
    import requests
    if not re.fullmatch(r"[A-Za-z0-9]{6}", answer or ""):
        raise RuntimeError("A six-character CAPTCHA answer is required")
    account = json.loads(windows_dpapi((PRIVATE / "application-admin.dpapi").read_bytes()))
    challenge = json.loads((REPORTS / "captcha-state.json").read_text())
    origin = public_origin(challenge.pop("origin", "http://127.0.0.1:18000"))
    response = requests.post(origin + "/management/api/v1/auth/login",
                             json={"email": account["email"], "password": account["password"],
                                   **challenge, "captchaAnswer": answer}, timeout=20)
    if response.status_code != 200:
        print(json.dumps({"login_status": response.status_code, "error_code": response.json().get("errorCode")}))
        raise RuntimeError("Operator login failed")
    session = response.json()["data"]
    profile = requests.get(origin + "/management/api/v1/auth/me",
                           headers={"Authorization": "Bearer " + session["accessToken"]}, timeout=20)
    profile.raise_for_status()
    (PRIVATE / "operator-session.dpapi").write_bytes(windows_dpapi(json.dumps(session).encode(), protect=True))
    data = profile.json()["data"]
    report = {"operatorLoginThroughCaptchaGateway": True, "profile": profile.status_code,
              "role": data.get("role"), "permissionCount": len(data.get("permissions", [])), "tokensPrinted": False}
    (REPORTS / "login-smoke.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report))


def inspect_github(branch="main", workflow="ci.yml"):
    repo = github_api("repos/" + REPOSITORY)
    main = github_api("repos/" + REPOSITORY + "/git/ref/heads/" + urllib.parse.quote(branch, safe="/"))
    query = urllib.parse.urlencode({"branch": branch, "per_page": 4})
    runs = github_api("repos/" + REPOSITORY + "/actions/workflows/" + urllib.parse.quote(workflow, safe="") + "/runs?" + query)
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
    parser.add_argument("action", choices=("inspect", "prepare-credential", "prepare-key", "secure-local-key", "install-key", "bootstrap-registry", "bootstrap-topics", "bootstrap-backup", "backup-and-verify", "bootstrap-verifier", "enable-deploy", "configure-public-origin", "check-public-health", "dispatch-health", "http-smoke", "fetch-captcha", "login-check", "open-tunnel", "configure-web-forward", "fetch-admin", "inspect-registry-access", "bootstrap-git-access", "promote-release", "promote-gitops", "inspect-github", "inspect-ci-log", "deploy-elk", "verify-elk", "fetch-elk-account", "run", "upload"))
    parser.add_argument("--port", type=int, default=22)
    parser.add_argument("--branch", default="main")
    parser.add_argument("--workflow", default="ci.yml")
    parser.add_argument("--interactive", action="store_true")
    parser.add_argument("--run-id", type=int)
    parser.add_argument("--sha")
    parser.add_argument("--origin", default="http://127.0.0.1:18000")
    parser.add_argument("--captcha-answer")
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
    if args.action == "secure-local-key":
        secure_local_key()
        return
    if args.action == "inspect-github":
        inspect_github(args.branch, args.workflow)
        return
    if args.action == "inspect-ci-log":
        if not args.run_id:
            raise RuntimeError("Run id is required")
        inspect_ci_log(args.run_id)
        return
    if args.action == "inspect-registry-access":
        inspect_registry_access()
        return
    if args.action == "promote-gitops":
        promote_release(None, args.sha, args.branch)
        return
    if args.action == "check-public-health":
        check_public_health(args.origin)
        return
    if args.action == "dispatch-health":
        github_api(f"repos/{REPOSITORY}/actions/workflows/vps-health.yml/dispatches", data={"ref": "main"})
        print(json.dumps({"health_workflow_dispatched": True}))
        return
    if args.action in ("http-smoke", "fetch-captcha", "login-check"):
        if args.action == "http-smoke": http_smoke(args.origin)
        elif args.action == "fetch-captcha": fetch_captcha(args.origin)
        else: login_check(args.captcha_answer)
        return
    if args.action == "configure-public-origin":
        origin = public_origin(args.origin)
        path = f"repos/{REPOSITORY}/actions/variables/VPS_PUBLIC_ORIGIN"
        try:
            github_api(path, data={"name": "VPS_PUBLIC_ORIGIN", "value": origin}, method="PATCH")
        except RuntimeError as error:
            if str(error) != "GitHub API HTTP 404":
                raise
            github_api(f"repos/{REPOSITORY}/actions/variables", data={"name": "VPS_PUBLIC_ORIGIN", "value": origin})
        print(json.dumps({"public_origin": origin}))
        return
    if args.action == "enable-deploy":
        github_api(f"repos/{REPOSITORY}/actions/variables/VPS_DEPLOY_ENABLED",
                   data={"name": "VPS_DEPLOY_ENABLED", "value": "true"}, method="PATCH")
        print(json.dumps({"automatic_main_deploy_enabled": True}))
        return
    client = connect(args.port, interactive=args.interactive)
    try:
        if args.action in ("deploy-elk", "verify-elk", "fetch-elk-account"):
            import elk
            operation = {"deploy-elk": elk.deploy, "verify-elk": elk.verify, "fetch-elk-account": elk.fetch_account}[args.action]
            operation(client, sys.modules[__name__])
        elif args.action == "inspect":
            inspect(client)
        elif args.action == "install-key":
            install_key(client)
        elif args.action == "bootstrap-registry":
            bootstrap_registry(client)
        elif args.action == "bootstrap-git-access":
            bootstrap_git_access(client)
        elif args.action == "promote-release":
            promote_release(client, args.sha, args.branch)
        elif args.action == "bootstrap-backup":
            bootstrap_backup(client)
        elif args.action == "bootstrap-verifier":
            bootstrap_verifier(client)
        elif args.action == "configure-web-forward":
            configure_web_forward(client)
        elif args.action == "open-tunnel":
            open_tunnel(client)
        elif args.action == "fetch-admin":
            fetch_admin(client)
        elif args.action == "backup-and-verify":
            backup_and_verify(client)
        elif args.action == "bootstrap-topics":
            bootstrap_topics(client)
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
            # Mặc định tắt toàn bộ đầu ra vì cả thông báo lỗi cũng có thể chứa thông tin bí mật.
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
        # Thông báo ngoại lệ của thư viện có thể làm lộ thông tin xác thực khi được in ra.
        print(json.dumps({"error_type": type(error).__name__, "detail": "Operation failed; secret-bearing output suppressed"}))
        raise SystemExit(1) from None
