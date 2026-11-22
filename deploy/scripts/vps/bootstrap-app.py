"""After migrations: initialize one operator account and the Core CDC connector."""
import base64
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import secrets
import subprocess
import urllib.request
from uuid import uuid4


def sql(body):
    result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "exec", "-i", "deployment/postgres", "--",
                             "psql", "-U", "postgres", "-d", "s2s_core", "-v", "ON_ERROR_STOP=1", "-At"],
                            input=body, capture_output=True, text=True, timeout=60)
    if result.returncode:
        raise RuntimeError("Database bootstrap failed; sensitive output suppressed")
    return result.stdout.strip()


if not Path("/opt/s2s/bootstrap/managed-host").exists() or sql("select to_regclass('public.users')") != "users":
    raise SystemExit("Core migrations must finish before account bootstrap")
path = Path("/opt/s2s/private/application-admin.json")
if path.exists():
    account = json.loads(path.read_text())
else:
    account = {"id": str(uuid4()), "email": "admin@vps.local", "password": secrets.token_urlsafe(24)}
    with path.open("x") as file:
        os.chmod(path, 0o600)
        json.dump(account, file)
salt = secrets.token_bytes(16)
key = hashlib.pbkdf2_hmac("sha256", account["password"].encode(), salt, 100000, dklen=32)
hashed = "pbkdf2$100000$" + base64.b64encode(salt).decode() + "$" + base64.b64encode(key).decode()
sql("insert into users(id,email,password_hash,display_name,role,status,created_at,row_version) values ('"
    + account["id"] + "','admin@vps.local','" + hashed + "','VPS administrator',1,1,now(),decode('0000000000000001','hex')) "
    "on conflict(email) do nothing;")
sql("do $$ begin if not exists(select 1 from pg_publication where pubname='s2s_core_outbox_publication') then "
    "create publication s2s_core_outbox_publication for table public.outbox_messages; end if; end $$; "
    "grant select on public.outbox_messages to core_cdc;")
result = subprocess.run(["k3s", "kubectl", "-n", "s2s-vps", "get", "service", "debezium-connect", "-o", "json"],
                        capture_output=True, text=True, check=True, timeout=15)
address = str(ipaddress.ip_address(json.loads(result.stdout)["spec"]["clusterIP"]))
config = json.loads(Path("/opt/s2s/bootstrap/core-outbox-connector.json").read_text())
config["publication.autocreate.mode"] = "disabled"
request = urllib.request.Request("http://" + address + ":8083/connectors/s2s-core-outbox/config",
                                 data=json.dumps(config).encode(), method="PUT", headers={"Content-Type": "application/json"})
with urllib.request.urlopen(request, timeout=30) as response:
    if response.status not in (200, 201):
        raise RuntimeError("CDC connector configuration failed")
print(json.dumps({"operator_account_initialized": True, "cdc_connector_configured": True, "credentials_printed": False}))
