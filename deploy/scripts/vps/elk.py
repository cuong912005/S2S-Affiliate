"""ELK transport helpers. Called through manage.py; never prints passwords."""
import json
import shlex
import sys


def deploy(client, transport):
    source = transport.ROOT / "deploy/vps/elk"
    destination = "/opt/s2s/elk"
    status, _, _ = transport.remote(client, "install -d -m 0750 " + destination)
    if status:
        raise RuntimeError("Could not create ELK configuration directory")
    with client.open_sftp() as sftp:
        for path in source.iterdir():
            if path.is_file():
                target = destination + "/" + path.name
                sftp.put(str(path), target)
                sftp.chmod(target, 0o640)

    def run(command, timeout=900):
        status, out, err = transport.remote(client, command, timeout=timeout)
        print(out, end="", flush=True)
        if status:
            print(err, file=sys.stderr, flush=True)
            raise RuntimeError("ELK stage failed")

    run("python3 /opt/s2s/elk/bootstrap.py prepare")
    run("python3 /opt/s2s/elk/stack.py | k3s kubectl apply -f -")
    run("k3s kubectl -n s2s-logging rollout status deployment/elasticsearch --timeout=900s", 930)
    run("python3 /opt/s2s/elk/bootstrap.py configure")
    for name in ("logstash", "kibana"):
        run("k3s kubectl -n s2s-logging rollout status deployment/" + name + " --timeout=900s", 930)
    run("k3s kubectl -n s2s-logging rollout status daemonset/filebeat --timeout=300s", 330)
    run("python3 /opt/s2s/elk/bootstrap.py setup-kibana")
    run("k3s kubectl -n s2s-logging patch cronjob elk-retention --type=merge -p '{\"spec\":{\"suspend\":false}}'")
    fetch_account(client, transport)


def fetch_account(client, transport):
    code = "import sys; sys.path.insert(0, '/opt/s2s/elk'); import bootstrap, json; print(json.dumps({'username':'s2s_logs','password':bootstrap.credentials()['viewer'],'url':'https://103.77.208.178/logs'}))"
    status, out, _ = transport.remote(client, "python3 -c " + shlex.quote(code))
    if status:
        raise RuntimeError("Could not retrieve Kibana account")
    account = json.loads(out)
    (transport.PRIVATE / "elk-account.dpapi").write_bytes(transport.windows_dpapi(json.dumps(account).encode(), protect=True))
    print(json.dumps({"account_saved_dpapi": True, "username": account["username"], "url": account["url"], "password_emitted": False}), flush=True)


def verify(client, transport):
    status, out, err = transport.remote(client, "python3 /opt/s2s/elk/bootstrap.py verify", timeout=450)
    if status:
        print(err, file=sys.stderr)
        raise RuntimeError("ELK acceptance check failed")
    report = json.loads(out)
    report["external_https"] = verify_external(transport)
    transport.REPORTS.mkdir(parents=True, exist_ok=True)
    (transport.REPORTS / "elk-verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))


def verify_external(transport):
    import requests
    account = json.loads(transport.windows_dpapi((transport.PRIVATE / "elk-account.dpapi").read_bytes()))
    origin = account["url"]
    session = requests.Session()
    session.headers["kbn-xsrf"] = "s2s-vps-acceptance"
    response = session.post(origin + "/internal/security/login", json={"providerType": "basic", "providerName": "basic",
        "currentURL": origin + "/login", "params": {"username": account["username"], "password": account["password"]}}, timeout=45)
    if response.status_code != 200:
        raise RuntimeError("External Kibana login failed")
    response = session.post(origin + "/api/console/proxy", params={"path": "s2s-logs-*/_search", "method": "POST"},
        json={"size": 0, "track_total_hits": True, "query": {"term": {"service.name": "gateway"}}}, timeout=45)
    if response.status_code != 200:
        raise RuntimeError("External Kibana console query failed")
    count = response.json()["hits"]["total"]["value"]
    if count < 1:
        raise RuntimeError("Gateway service filter returned no real logs")
    anonymous = requests.get(origin + "/app/discover", allow_redirects=False, timeout=30)
    return {"certificate_verified": True, "login_http": 200, "console_query_http": 200,
            "gateway_documents": count, "anonymous_redirect_to_login": anonymous.status_code == 302 and "/login" in anonymous.headers.get("Location", "")}
