"""Remote ELK setup/checks. Credentials and log bodies never reach stdout."""
import argparse
import base64
import datetime
import json
from pathlib import Path
import secrets
import subprocess
import time
import urllib.error
import urllib.request

NS = "s2s-logging"


def kubectl(*args, data=None):
    result = subprocess.run(["k3s", "kubectl", *args], input=json.dumps(data) if data is not None else None,
                            capture_output=True, text=True, timeout=180)
    if result.returncode:
        raise RuntimeError("Kubernetes operation failed: " + " ".join(args[:3]))
    return result.stdout


def credentials():
    return {key: base64.b64decode(value).decode() for key, value in
            json.loads(kubectl("-n", NS, "get", "secret", "elk-credentials", "-o", "json"))["data"].items()}


def endpoint(service, port):
    doc = json.loads(kubectl("-n", NS, "get", "service", service, "-o", "json"))
    return "http://" + doc["spec"]["clusterIP"] + ":" + str(port)


def api(origin, path, *, user="elastic", password=None, data=None, method=None, headers=None):
    values = {"Content-Type": "application/json", **(headers or {})}
    if password is not None:
        values["Authorization"] = "Basic " + base64.b64encode((user + ":" + password).encode()).decode()
    req = urllib.request.Request(origin + path, data=json.dumps(data).encode() if data is not None else None,
                                 headers=values, method=method)
    with urllib.request.urlopen(req, timeout=45) as response:
        body = response.read()
        if body and "json" in response.headers.get("Content-Type", ""):
            return json.loads(body)
        return {"http_status": response.status}


def prepare():
    kubectl("apply", "-f", "-", data={"apiVersion": "v1", "kind": "Namespace", "metadata": {"name": NS}})
    existing = kubectl("-n", NS, "get", "secret", "elk-credentials", "--ignore-not-found", "-o", "name")
    if not existing.strip():
        keys = ("elastic", "kibana", "logstash", "viewer", "retention", "session-key", "objects-key", "reporting-key")
        kubectl("create", "-f", "-", data={"apiVersion": "v1", "kind": "Secret", "metadata": {"name": "elk-credentials", "namespace": NS},
                "type": "Opaque", "stringData": {key: secrets.token_urlsafe(36) for key in keys}})
    Path("/etc/sysctl.d/90-s2s-elasticsearch.conf").write_text("vm.max_map_count=1048576\n")
    subprocess.run(["sysctl", "-q", "-w", "vm.max_map_count=1048576"], check=True, capture_output=True)
    print(json.dumps({"credentials_ready": True, "vm_max_map_count": 1048576}))


def configure():
    values = credentials()
    es = endpoint("elasticsearch", 9200)

    def elastic(path, **kwargs):
        return api(es, path, password=values["elastic"], **kwargs)

    elastic("/_security/user/kibana_system/_password", data={"password": values["kibana"]}, method="POST")
    roles = {
        "s2s_logstash": {"cluster": ["monitor"], "indices": [{"names": ["s2s-logs-*"], "privileges": ["create_index", "write"]}]},
        "s2s_logs_reader": {"cluster": ["monitor"], "indices": [{"names": ["s2s-logs-*"], "privileges": ["read", "view_index_metadata"]}]},
        "s2s_retention": {"cluster": ["monitor"], "indices": [{"names": ["s2s-logs-*"], "privileges": ["monitor", "delete_index", "view_index_metadata"]}]},
    }
    for name, role in roles.items():
        elastic("/_security/role/" + name, data=role, method="PUT")
    for name, key, assigned in (("s2s_logstash", "logstash", ["s2s_logstash"]),
                                ("s2s_logs", "viewer", ["s2s_logs_reader", "kibana_admin"]),
                                ("s2s_retention", "retention", ["s2s_retention"])):
        elastic("/_security/user/" + name, data={"password": values[key], "roles": assigned}, method="PUT")
    elastic("/_ilm/policy/s2s-logs-7d", method="PUT", data={"policy": {"phases": {
        "hot": {"actions": {}}, "delete": {"min_age": "7d", "actions": {"delete": {}}}}}})
    elastic("/_index_template/s2s-logs", method="PUT", data={"index_patterns": ["s2s-logs-*"], "priority": 200,
        "template": {"settings": {"number_of_shards": 1, "number_of_replicas": 0,
            "index.lifecycle.name": "s2s-logs-7d", "index.mapping.total_fields.limit": 1500},
            "mappings": {"properties": {
                "@timestamp": {"type": "date"}, "message": {"type": "text"}, "level": {"type": "keyword"},
                "logger": {"type": "keyword"}, "traceId": {"type": "keyword"}, "logType": {"type": "keyword"},
                "ingest_route": {"type": "keyword"}, "service": {"properties": {"name": {"type": "keyword"}, "environment": {"type": "keyword"}}},
                "kubernetes": {"properties": {"namespace": {"type": "keyword"}, "pod": {"properties": {"name": {"type": "keyword"}}},
                    "container": {"properties": {"name": {"type": "keyword"}}}}}}}}})
    print(json.dumps({"native_authentication": True, "roles_configured": True, "ilm_days": 7, "index_template_ready": True}))


def normalize_services():
    values = credentials()
    es = endpoint("elasticsearch", 9200)
    task = api(es, "/s2s-logs-*/_update_by_query?conflicts=proceed&refresh=true&wait_for_completion=false",
        password=values["elastic"], data={"query": {"exists": {"field": "kubernetes.labels.app"}}, "script": {
            "lang": "painless", "source": "if (ctx._source.service.name == ctx._source.kubernetes.labels.app) { ctx.op = 'noop' } else { ctx._source.service.name = ctx._source.kubernetes.labels.app }"}})["task"]
    for _ in range(120):
        status = api(es, "/_tasks/" + task, password=values["elastic"])
        if status["completed"]:
            result = status["response"]
            break
        time.sleep(2)
    else:
        raise RuntimeError("Service normalization is still running")
    print(json.dumps({"normalized_service_names": result["updated"], "failures": len(result.get("failures", []))}))


def setup_kibana():
    values = credentials()
    kb = endpoint("kibana", 5601) + "/logs"

    def kibana(path, **kwargs):
        return api(kb, path, password=values["elastic"], headers={"kbn-xsrf": "s2s-vps-setup"}, **kwargs)

    kibana("/api/data_views/data_view", method="POST", data={"override": True, "data_view": {
        "id": "s2s-vps-logs", "title": "s2s-logs-*", "name": "S2S VPS logs", "timeFieldName": "@timestamp"}})
    kibana("/api/data_views/default", method="POST", data={"data_view_id": "s2s-vps-logs", "force": True})
    searches = (("all", "S2S VPS - All logs", ""), ("errors", "S2S VPS - Errors", 'level : ("ERROR" or "FATAL" or "WARN" or "WARNING")'),
                ("gateway", "S2S VPS - Gateway", 'service.name : "gateway"'), ("fraud", "S2S VPS - Fraud", 'service.name : ("fraud-api" or "fraud-worker")'))
    for name, title, query in searches:
        kibana("/api/saved_objects/search/s2s-vps-" + name + "?overwrite=true", method="POST", data={
            "attributes": {"title": title, "columns": ["service.name", "level", "message", "kubernetes.pod.name", "ingest_route"],
                "sort": [["@timestamp", "desc"]], "kibanaSavedObjectMeta": {"searchSourceJSON": json.dumps({
                    "query": {"query": query, "language": "kuery"}, "filter": [], "indexRefName": "kibanaSavedObjectMeta.searchSourceJSON.index"})}},
            "references": [{"name": "kibanaSavedObjectMeta.searchSourceJSON.index", "type": "index-pattern", "id": "s2s-vps-logs"}]})
    kibana("/api/kibana/settings", method="POST", data={"changes": {"defaultRoute": "/app/discover#/view/s2s-vps-all",
        "timepicker:timeDefaults": json.dumps({"from": "now-24h", "to": "now"})}})
    print(json.dumps({"data_view": "s2s-logs-*", "saved_searches": 4, "default_time_range": "24h"}))


def verify():
    values = credentials()
    es = endpoint("elasticsearch", 9200)
    marker = "elk-e2e-" + secrets.token_hex(8)
    kubectl("create", "-f", "-", data={"apiVersion": "batch/v1", "kind": "Job", "metadata": {"name": marker, "namespace": "s2s-vps"},
        "spec": {"ttlSecondsAfterFinished": 300, "activeDeadlineSeconds": 120, "backoffLimit": 0,
            "template": {"spec": {"automountServiceAccountToken": False, "restartPolicy": "Never", "containers": [{
                "name": "elk-log-probe", "image": "python:3.12.12-alpine3.22", "command": ["python", "-c", "print('" + marker + " container route accepted')"],
                "resources": {"requests": {"cpu": "10m", "memory": "16Mi"}, "limits": {"cpu": "100m", "memory": "32Mi"}}}]}}}})
    # Kiểm tra luồng nhận HTTP tùy chọn, độc lập với cấu hình NLog của ứng dụng khi triển khai.
    api(endpoint("logstash", 8080), "/", data={"message": marker + " http route accepted", "service": {"name": "elk-http-probe"}, "level": "INFO"})
    query = {"size": 0, "query": {"match_phrase": {"message": marker}}, "aggs": {"routes": {"terms": {"field": "ingest_route"}}}}
    for _ in range(60):
        result = api(es, "/s2s-logs-*/_search", user="s2s_logs", password=values["viewer"], data=query)
        routes = {row["key"]: row["doc_count"] for row in result["aggregations"]["routes"]["buckets"]}
        if routes.get("filebeat", 0) and routes.get("http", 0):
            break
        time.sleep(5)
    else:
        raise RuntimeError("End-to-end log probe did not arrive on both inputs")
    summary = api(es, "/s2s-logs-*/_search", user="s2s_logs", password=values["viewer"], data={"size": 0, "track_total_hits": True,
        "aggs": {"services": {"terms": {"field": "service.name", "size": 50}}, "routes": {"terms": {"field": "ingest_route"}}}})
    unauthenticated = False
    try:
        api(es, "/s2s-logs-*/_count")
    except urllib.error.HTTPError as error:
        unauthenticated = error.code == 401
    import http.cookiejar
    jar = http.cookiejar.CookieJar()
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    origin = "https://103.77.208.178/logs"
    payload = {"providerType": "basic", "providerName": "basic", "currentURL": origin + "/login", "params": {"username": "s2s_logs", "password": values["viewer"]}}
    req = urllib.request.Request(origin + "/internal/security/login", data=json.dumps(payload).encode(), headers={"Content-Type": "application/json", "kbn-xsrf": "true"})
    with opener.open(req, timeout=45) as response:
        login_status = response.status
    with opener.open(origin + "/app/discover", timeout=45) as response:
        discover_status = response.status
    cookies_secure = any(cookie.secure for cookie in jar)
    application_services = {"frontend", "gateway", "core-management-api", "core-dashboard-api", "core-tracking-api",
        "core-postback-api", "notification-api", "fraud-api", "core-import-worker", "core-export-worker",
        "core-report-worker", "core-reconciliation-worker", "fraud-worker"}
    found_services = {row["key"] for row in summary["aggregations"]["services"]["buckets"]}
    assert application_services <= found_services, "Missing application service log metadata"
    report = {"checked_at": datetime.datetime.now(datetime.timezone.utc).isoformat(), "url": origin,
        "probe_marker": marker, "probe_routes": routes, "total_documents": summary["hits"]["total"],
        "services": summary["aggregations"]["services"]["buckets"], "routes": summary["aggregations"]["routes"]["buckets"],
        "elasticsearch_anonymous_denied": unauthenticated, "kibana_login_http": login_status,
        "discover_http": discover_status, "secure_session_cookie": cookies_secure,
        "application_services_with_logs": len(application_services),
        "cluster": api(es, "/_cluster/health", password=values["elastic"]),
        "ilm": api(es, "/s2s-logs-*/_ilm/explain", password=values["elastic"])}
    assert unauthenticated and login_status == 200 and discover_status == 200 and cookies_secure
    Path("/opt/s2s/reports/elk-verification.json").write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("stage", choices=["prepare", "configure", "setup-kibana", "normalize-services", "verify"])
    args = parser.parse_args()
    {"prepare": prepare, "configure": configure, "setup-kibana": setup_kibana, "normalize-services": normalize_services, "verify": verify}[args.stage]()
