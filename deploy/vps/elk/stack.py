"""Render the isolated, single-node VPS ELK installation as Kubernetes JSON."""
import hashlib
import json
from pathlib import Path

BASE = Path(__file__).resolve().parent
NAMESPACE = "s2s-logging"
VERSION = "8.19.26"


def render():
    items = []

    def add(kind, name, **fields):
        api = {"Deployment": "apps/v1", "DaemonSet": "apps/v1", "CronJob": "batch/v1",
               "NetworkPolicy": "networking.k8s.io/v1", "ClusterRole": "rbac.authorization.k8s.io/v1",
               "ClusterRoleBinding": "rbac.authorization.k8s.io/v1", "IngressRoute": "traefik.io/v1alpha1"}.get(kind, "v1")
        metadata = {"name": name, "labels": {"app.kubernetes.io/part-of": "s2s-elk"}}
        if kind not in ("Namespace", "ClusterRole", "ClusterRoleBinding"):
            metadata["namespace"] = NAMESPACE
        doc = {"apiVersion": api, "kind": kind, "metadata": metadata, **fields}
        items.append(doc)
        return doc

    def secret_env(name, key):
        return {"name": name, "valueFrom": {"secretKeyRef": {"name": "elk-credentials", "key": key}}}

    def resources(memory, limit, cpu="100m"):
        return {"requests": {"cpu": cpu, "memory": memory}, "limits": {"cpu": "1", "memory": limit}}

    def service(name, ports):
        add("Service", name, spec={"type": "ClusterIP", "selector": {"app": name},
                                   "ports": [{"name": n, "port": p, "targetPort": p} for n, p in ports]})

    def workload(name, container, volumes=(), kind="Deployment", **pod_extra):
        pod = {"automountServiceAccountToken": False, "terminationGracePeriodSeconds": 60,
               "securityContext": {"fsGroup": 1000, "seccompProfile": {"type": "RuntimeDefault"}},
               "containers": [container], "volumes": list(volumes), **pod_extra}
        metadata = {"labels": {"app": name}}
        if name in ("filebeat", "logstash"):
            filename = "filebeat.yml" if name == "filebeat" else "logstash.conf"
            config_hash = hashlib.sha256((BASE / filename).read_bytes()).hexdigest()
            metadata["annotations"] = {"checksum/config": config_hash}
        spec = {"selector": {"matchLabels": {"app": name}},
                "template": {"metadata": metadata, "spec": pod}}
        if kind == "Deployment":
            spec.update(replicas=1, strategy={"type": "Recreate"}, revisionHistoryLimit=2)
        add(kind, name, spec=spec)

    add("Namespace", NAMESPACE)
    add("ConfigMap", "elk-config", data={
        "filebeat.yml": (BASE / "filebeat.yml").read_text(),
        "logstash.conf": (BASE / "logstash.conf").read_text(),
        "logstash.yml": "http.host: 0.0.0.0\nxpack.monitoring.enabled: false\npipeline.workers: 1\npipeline.batch.size: 64\nqueue.type: persisted\nqueue.max_bytes: 256mb\nqueue.checkpoint.writes: 128\n",
        "retention.py": (BASE / "retention.py").read_text(),
    })
    for name, size in (("elasticsearch-data", "6Gi"), ("logstash-data", "1Gi")):
        add("PersistentVolumeClaim", name, spec={"accessModes": ["ReadWriteOnce"],
            "storageClassName": "local-path-retain", "resources": {"requests": {"storage": size}}})

    safe = {"runAsUser": 1000, "runAsNonRoot": True, "allowPrivilegeEscalation": False,
            "capabilities": {"drop": ["ALL"]}}
    es = {"name": "elasticsearch", "image": f"docker.elastic.co/elasticsearch/elasticsearch:{VERSION}",
        "securityContext": safe, "resources": resources("768Mi", "1536Mi"),
        "env": [{"name": k, "value": v} for k, v in {
            "discovery.type": "single-node", "cluster.name": "s2s-vps-logs", "network.host": "0.0.0.0",
            "xpack.security.enabled": "true", "xpack.security.http.ssl.enabled": "false",
            "xpack.security.transport.ssl.enabled": "false", "xpack.ml.enabled": "false",
            "ES_JAVA_OPTS": "-Xms512m -Xmx512m", "ingest.geoip.downloader.enabled": "false"}.items()]
            + [secret_env("ELASTIC_PASSWORD", "elastic")],
        "ports": [{"containerPort": 9200}],
        "volumeMounts": [{"name": "data", "mountPath": "/usr/share/elasticsearch/data"}],
        "startupProbe": {"tcpSocket": {"port": 9200}, "periodSeconds": 10, "failureThreshold": 60},
        "readinessProbe": {"exec": {"command": ["bash", "-c", 'curl -fsS -u "elastic:$ELASTIC_PASSWORD" "http://127.0.0.1:9200/_cluster/health?wait_for_status=yellow&timeout=3s" >/dev/null']}, "periodSeconds": 20},
        "livenessProbe": {"tcpSocket": {"port": 9200}, "periodSeconds": 30, "failureThreshold": 5}}
    workload("elasticsearch", es, [{"name": "data", "persistentVolumeClaim": {"claimName": "elasticsearch-data"}}])
    service("elasticsearch", [("http", 9200)])

    ls = {"name": "logstash", "image": f"docker.elastic.co/logstash/logstash:{VERSION}",
        "securityContext": safe, "resources": resources("384Mi", "768Mi"),
        "env": [secret_env("LOGSTASH_PASSWORD", "logstash"), {"name": "LS_JAVA_OPTS", "value": "-Xms256m -Xmx256m -XX:MaxDirectMemorySize=128m"}],
        "ports": [{"containerPort": p} for p in (5044, 8080, 9600)],
        "volumeMounts": [{"name": "config", "mountPath": "/usr/share/logstash/pipeline/logstash.conf", "subPath": "logstash.conf"},
            {"name": "config", "mountPath": "/usr/share/logstash/config/logstash.yml", "subPath": "logstash.yml"},
            {"name": "data", "mountPath": "/usr/share/logstash/data"}],
        "startupProbe": {"tcpSocket": {"port": 5044}, "periodSeconds": 10, "failureThreshold": 60},
        "readinessProbe": {"tcpSocket": {"port": 5044}, "periodSeconds": 10},
        "livenessProbe": {"httpGet": {"path": "/", "port": 9600}, "periodSeconds": 30, "failureThreshold": 5}}
    workload("logstash", ls, [{"name": "config", "configMap": {"name": "elk-config"}},
        {"name": "data", "persistentVolumeClaim": {"claimName": "logstash-data"}}])
    service("logstash", [("beats", 5044), ("http", 8080)])

    kb = {"name": "kibana", "image": f"docker.elastic.co/kibana/kibana:{VERSION}",
        "securityContext": safe, "resources": resources("384Mi", "896Mi"),
        "env": [{"name": k, "value": v} for k, v in {
            "SERVER_HOST": "0.0.0.0", "SERVER_BASEPATH": "/logs", "SERVER_REWRITEBASEPATH": "true",
            "SERVER_PUBLICBASEURL": "https://103.77.208.178/logs", "ELASTICSEARCH_HOSTS": '["http://elasticsearch:9200"]',
            "ELASTICSEARCH_USERNAME": "kibana_system", "NODE_OPTIONS": "--max-old-space-size=512",
            "TELEMETRY_ENABLED": "false", "XPACK_SECURITY_SECURECOOKIES": "true"}.items()]
            + [secret_env("ELASTICSEARCH_PASSWORD", "kibana"), secret_env("XPACK_SECURITY_ENCRYPTIONKEY", "session-key"),
               secret_env("XPACK_ENCRYPTEDSAVEDOBJECTS_ENCRYPTIONKEY", "objects-key"), secret_env("XPACK_REPORTING_ENCRYPTIONKEY", "reporting-key")],
        "ports": [{"containerPort": 5601}],
        "startupProbe": {"httpGet": {"path": "/logs/api/status", "port": 5601}, "periodSeconds": 10, "failureThreshold": 90},
        "readinessProbe": {"httpGet": {"path": "/logs/api/status", "port": 5601}, "periodSeconds": 20},
        "livenessProbe": {"tcpSocket": {"port": 5601}, "periodSeconds": 30, "failureThreshold": 5}}
    workload("kibana", kb)
    service("kibana", [("http", 5601)])
    add("IngressRoute", "s2s-kibana", spec={"entryPoints": ["websecure"], "routes": [{
        "match": "Host(`103.77.208.178`) && (Path(`/logs`) || PathPrefix(`/logs/`))", "kind": "Rule", "priority": 100,
        "services": [{"name": "kibana", "port": 5601}]}], "tls": {}})

    add("ServiceAccount", "filebeat")
    add("ClusterRole", "s2s-filebeat", rules=[
        {"apiGroups": [""], "resources": ["pods", "namespaces", "nodes"], "verbs": ["get", "list", "watch"]},
        {"apiGroups": ["apps"], "resources": ["replicasets"], "verbs": ["get", "list", "watch"]},
        {"apiGroups": ["batch"], "resources": ["jobs"], "verbs": ["get", "list", "watch"]}])
    add("ClusterRoleBinding", "s2s-filebeat", roleRef={"apiGroup": "rbac.authorization.k8s.io", "kind": "ClusterRole", "name": "s2s-filebeat"},
        subjects=[{"kind": "ServiceAccount", "name": "filebeat", "namespace": NAMESPACE}])
    fb = {"name": "filebeat", "image": f"docker.elastic.co/beats/filebeat:{VERSION}",
        "args": ["-e", "--strict.perms=false"], "resources": resources("64Mi", "192Mi", "50m"),
        "securityContext": {"runAsUser": 0, "allowPrivilegeEscalation": False, "capabilities": {"drop": ["ALL"]}},
        "env": [{"name": "NODE_NAME", "valueFrom": {"fieldRef": {"fieldPath": "spec.nodeName"}}}],
        "volumeMounts": [{"name": "config", "mountPath": "/usr/share/filebeat/filebeat.yml", "subPath": "filebeat.yml", "readOnly": True},
            {"name": "logs", "mountPath": "/var/log", "readOnly": True}, {"name": "data", "mountPath": "/usr/share/filebeat/data"}],
        "readinessProbe": {"httpGet": {"path": "/", "port": 5066}, "periodSeconds": 10},
        "livenessProbe": {"httpGet": {"path": "/", "port": 5066}, "initialDelaySeconds": 30, "periodSeconds": 30}}
    workload("filebeat", fb, [{"name": "config", "configMap": {"name": "elk-config"}},
        {"name": "logs", "hostPath": {"path": "/var/log", "type": "Directory"}},
        {"name": "data", "hostPath": {"path": "/var/lib/s2s-filebeat", "type": "DirectoryOrCreate"}}],
        kind="DaemonSet", serviceAccountName="filebeat", automountServiceAccountToken=True,
        tolerations=[{"operator": "Exists", "effect": "NoSchedule"}])

    add("CronJob", "elk-retention", spec={"schedule": "*/15 * * * *", "suspend": True, "concurrencyPolicy": "Forbid",
        "successfulJobsHistoryLimit": 1, "failedJobsHistoryLimit": 2,
        "jobTemplate": {"spec": {"activeDeadlineSeconds": 180, "backoffLimit": 1, "template": {
            "metadata": {"labels": {"app": "elk-retention"}}, "spec": {"restartPolicy": "Never", "automountServiceAccountToken": False,
                "containers": [{"name": "cleanup", "image": "python:3.12.12-alpine3.22", "command": ["python", "/config/retention.py"],
                    "resources": resources("16Mi", "64Mi", "10m"), "securityContext": safe,
                    "env": [secret_env("RETENTION_PASSWORD", "retention")],
                    "volumeMounts": [{"name": "config", "mountPath": "/config", "readOnly": True}]}],
                "volumes": [{"name": "config", "configMap": {"name": "elk-config"}}]}}}}})

    # Mặc định cô lập lưu lượng vào và chỉ cho phép các luồng đã khai báo. Lưu lượng ra vẫn phục vụ
    # DNS và các truy vấn siêu dữ liệu Kubernetes có xác thực của Filebeat.
    add("NetworkPolicy", "elk-ingress", spec={"podSelector": {}, "policyTypes": ["Ingress"], "ingress": [
        {"from": [{"podSelector": {}}]},
    ]})
    for name, namespace, ports in (("kibana", "kube-system", [5601]), ("logstash", "s2s-vps", [8080])):
        add("NetworkPolicy", name + "-clients", spec={"podSelector": {"matchLabels": {"app": name}}, "policyTypes": ["Ingress"],
            "ingress": [{"from": [{"namespaceSelector": {"matchLabels": {"kubernetes.io/metadata.name": namespace}}}],
                         "ports": [{"protocol": "TCP", "port": port} for port in ports]}]})
    return {"apiVersion": "v1", "kind": "List", "items": items}


if __name__ == "__main__":
    print(json.dumps(render()))
