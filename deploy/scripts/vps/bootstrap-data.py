"""Run on the VPS: create persistent data services and private runtime secrets.

No root login password is accepted here. Service credentials are generated on
the server, retained on rerun, and never printed. Kubernetes Secrets are sent
through stdin rather than command arguments or last-applied annotations.
"""
import base64
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import secrets
import subprocess
import sys

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.hazmat.primitives.serialization import pkcs12
from cryptography.x509.oid import NameOID

NS = "s2s-vps"
BASE = Path("/opt/s2s/private")


def kube(*args, payload=None):
    result = subprocess.run(["k3s", "kubectl", *args],
                            input=json.dumps(payload) if payload is not None else None,
                            capture_output=True, text=True, timeout=90)
    if result.returncode:
        raise RuntimeError("Kubernetes operation failed; output suppressed")
    return result.stdout


def secret(name, values):
    if kube("-n", NS, "get", "secret", name, "--ignore-not-found", "-o", "name").strip():
        return
    kube("create", "-f", "-", payload={"apiVersion": "v1", "kind": "Secret",
         "metadata": {"name": name, "namespace": NS}, "type": "Opaque",
         "data": {key: base64.b64encode(value if isinstance(value, bytes) else value.encode()).decode()
                  for key, value in values.items()}})


def apply(document):
    # Tránh lưu bản sao thông tin bí mật trong chú thích last-applied.
    kube("apply", "--server-side", "--field-manager=s2s-vps-bootstrap", "-f", "-", payload=document)


def pvc(name, size):
    apply({"apiVersion": "v1", "kind": "PersistentVolumeClaim",
           "metadata": {"name": name, "namespace": NS},
           "spec": {"accessModes": ["ReadWriteOnce"], "storageClassName": "local-path-retain",
                    "resources": {"requests": {"storage": size}}}})


def service(name, port):
    apply({"apiVersion": "v1", "kind": "Service", "metadata": {"name": name, "namespace": NS},
           "spec": {"type": "ClusterIP", "selector": {"app": name},
                    "ports": [{"port": port, "targetPort": port}]}})


def deployment(name, container, *, volumes=(), init=(), memory="512Mi", fs_group=None):
    container.setdefault("resources", {"requests": {"cpu": "50m", "memory": "128Mi"},
                                       "limits": {"cpu": "1", "memory": memory}})
    spec = {"automountServiceAccountToken": False, "containers": [container], "volumes": list(volumes),
            "terminationGracePeriodSeconds": 60}
    if init:
        spec["initContainers"] = list(init)
    if fs_group:
        spec["securityContext"] = {"fsGroup": fs_group}
    apply({"apiVersion": "apps/v1", "kind": "Deployment", "metadata": {"name": name, "namespace": NS},
           "spec": {"replicas": 1, "strategy": {"type": "Recreate"},
                    "selector": {"matchLabels": {"app": name}},
                    "template": {"metadata": {"labels": {"app": name}}, "spec": spec}}})


def main():
    if os.getuid() != 0 or not Path("/opt/s2s/bootstrap/managed-host").exists():
        raise RuntimeError("Refusing an unmanaged host")
    BASE.mkdir(mode=0o700, exist_ok=True)
    state_file = BASE / "data-bootstrap.json"
    if state_file.exists():
        state = json.loads(state_file.read_text())
    else:
        state = {name: secrets.token_hex(24) for name in (
            "postgres", "core_migrator", "core_runtime", "core_cdc", "fraud_migrator", "fraud_runtime",
            "redis", "kafka", "keystore", "minio_access", "minio_secret", "jwt", "fraud_salt")}
        state["cluster_id"] = base64.urlsafe_b64encode(secrets.token_bytes(16)).decode().rstrip("=")
        with state_file.open("x") as file:
            os.chmod(state_file, 0o600)
            json.dump(state, file)

    def connection(db, user):
        return f"Host=postgres;Port=5432;Database={db};Username={user};Password={state[user]};Maximum Pool Size=12"

    sql = []
    for user in ("core_migrator", "core_runtime", "fraud_migrator", "fraud_runtime", "core_cdc"):
        replication = " REPLICATION" if user == "core_cdc" else ""
        sql.append(f"CREATE ROLE {user} LOGIN{replication} PASSWORD '{state[user]}';")
    for database, prefix in (("s2s_core", "core"), ("s2s_fraud", "fraud")):
        sql.extend([f"CREATE DATABASE {database} OWNER {prefix}_migrator;",
                    f"GRANT CONNECT ON DATABASE {database} TO {prefix}_runtime;", f"\\connect {database}",
                    f"ALTER SCHEMA public OWNER TO {prefix}_migrator;",
                    f"GRANT USAGE ON SCHEMA public TO {prefix}_runtime;",
                    f"ALTER DEFAULT PRIVILEGES FOR ROLE {prefix}_migrator IN SCHEMA public GRANT SELECT,INSERT,UPDATE,DELETE ON TABLES TO {prefix}_runtime;",
                    f"ALTER DEFAULT PRIVILEGES FOR ROLE {prefix}_migrator IN SCHEMA public GRANT USAGE,SELECT ON SEQUENCES TO {prefix}_runtime;"])
        if prefix == "core":
            sql.extend(["GRANT CONNECT ON DATABASE s2s_core TO core_cdc;", "GRANT USAGE ON SCHEMA public TO core_cdc;",
                        "ALTER DEFAULT PRIVILEGES FOR ROLE core_migrator IN SCHEMA public GRANT SELECT ON TABLES TO core_cdc;"])
    secret("s2s-db-admin", {"POSTGRES_PASSWORD": state["postgres"]})
    secret("s2s-db-init", {"init.sql": "\n".join(sql)})
    secret("s2s-core-runtime", {"ConnectionStrings__CoreDatabase": connection("s2s_core", "core_runtime")})
    secret("s2s-fraud-runtime", {"DATABASE_URL": f"postgresql://fraud_runtime:{state['fraud_runtime']}@postgres:5432/s2s_fraud",
                                  "FRAUD_HASH_SALT": state["fraud_salt"]})
    for prefix in ("core", "fraud"):
        secret(f"s2s-{prefix}-migration", {"MIGRATOR_CONNECTION_STRING": connection("s2s_" + prefix, prefix + "_migrator")})
    secret("s2s-jwt", {"Jwt__Secret": state["jwt"]})
    secret("s2s-redis", {"REDIS_PASSWORD": state["redis"],
                          "ConnectionStrings__Redis": f"redis:6379,password={state['redis']},abortConnect=false",
                          "REDIS_URL": f"redis://:{state['redis']}@redis:6379/1"})
    secret("s2s-kafka", {"Kafka__SaslUsername": "s2s", "Kafka__SaslPassword": state["kafka"],
                          "KAFKA_SASL_USERNAME": "s2s", "KAFKA_SASL_PASSWORD": state["kafka"]})
    secret("s2s-storage", {"MINIO_ACCESS_KEY": state["minio_access"], "MINIO_SECRET_KEY": state["minio_secret"]})
    secret("s2s-minio", {"MINIO_ROOT_USER": state["minio_access"], "MINIO_ROOT_PASSWORD": state["minio_secret"]})

    tls_file = BASE / "kafka-tls.json"
    if tls_file.exists():
        tls = {key: base64.b64decode(value) for key, value in json.loads(tls_file.read_text()).items()}
    else:
        now = dt.datetime.now(dt.timezone.utc)
        ca_key = rsa.generate_private_key(public_exponent=65537, key_size=3072)
        ca_name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "S2S VPS Kafka CA")])
        ca = (x509.CertificateBuilder().subject_name(ca_name).issuer_name(ca_name).public_key(ca_key.public_key())
              .serial_number(x509.random_serial_number()).not_valid_before(now - dt.timedelta(minutes=5))
              .not_valid_after(now + dt.timedelta(days=730))
              .add_extension(x509.BasicConstraints(ca=True, path_length=0), critical=True)
              .sign(ca_key, hashes.SHA256()))
        broker_key = rsa.generate_private_key(public_exponent=65537, key_size=3072)
        broker_name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "kafka")])
        broker = (x509.CertificateBuilder().subject_name(broker_name).issuer_name(ca_name)
                  .public_key(broker_key.public_key()).serial_number(x509.random_serial_number())
                  .not_valid_before(now - dt.timedelta(minutes=5)).not_valid_after(now + dt.timedelta(days=365))
                  .add_extension(x509.SubjectAlternativeName([x509.DNSName(value) for value in (
                      "kafka", "kafka.s2s-vps", "kafka.s2s-vps.svc", "kafka.s2s-vps.svc.cluster.local")]), critical=False)
                  .sign(ca_key, hashes.SHA256()))
        tls = {"ca.crt": ca.public_bytes(serialization.Encoding.PEM),
               "broker.p12": pkcs12.serialize_key_and_certificates(b"broker", broker_key, broker, [ca],
                             serialization.BestAvailableEncryption(state["keystore"].encode()))}
        with tls_file.open("x") as file:
            os.chmod(tls_file, 0o600)
            json.dump({key: base64.b64encode(value).decode() for key, value in tls.items()}, file)
    secret("s2s-kafka-ca", {"ca.crt": tls["ca.crt"]})
    salt = secrets.token_bytes(32)
    salted = hashlib.pbkdf2_hmac("sha512", state["kafka"].encode(), salt, 8192)
    scram = ('SCRAM-SHA-512=[name=s2s,iterations=8192,salt="' + base64.b64encode(salt).decode()
             + '",saltedpassword="' + base64.b64encode(salted).decode() + '"]')
    jaas = f'org.apache.kafka.common.security.scram.ScramLoginModule required username="s2s" password="{state["kafka"]}";'
    properties = {
        "process.roles": "broker,controller", "node.id": "1", "controller.quorum.voters": "1@kafka:9093",
        "listeners": "SASL_SSL://:9092,CONTROLLER://:9093", "advertised.listeners": "SASL_SSL://kafka:9092",
        "listener.security.protocol.map": "SASL_SSL:SASL_SSL,CONTROLLER:PLAINTEXT",
        "controller.listener.names": "CONTROLLER", "inter.broker.listener.name": "SASL_SSL",
        "sasl.enabled.mechanisms": "SCRAM-SHA-512", "sasl.mechanism.inter.broker.protocol": "SCRAM-SHA-512",
        "listener.name.sasl_ssl.scram-sha-512.sasl.jaas.config": jaas,
        "ssl.keystore.type": "PKCS12", "ssl.keystore.location": "/etc/kafka-config/broker.p12",
        "ssl.keystore.password": state["keystore"], "ssl.key.password": state["keystore"],
        "ssl.truststore.type": "PEM", "ssl.truststore.location": "/etc/kafka-config/ca.crt",
        "ssl.client.auth": "none", "log.dirs": "/var/lib/kafka/data",
        "offsets.topic.replication.factor": "1", "transaction.state.log.replication.factor": "1",
        "transaction.state.log.min.isr": "1", "default.replication.factor": "1", "min.insync.replicas": "1",
        "num.partitions": "1", "log.retention.hours": "24", "log.retention.bytes": "1073741824",
        "log.segment.bytes": "67108864", "auto.create.topics.enable": "true", "group.initial.rebalance.delay.ms": "0",
    }
    secret("s2s-kafka-broker", {**tls, "server.properties": "\n".join(f"{key}={value}" for key, value in properties.items()),
                                 "CLUSTER_ID": state["cluster_id"], "SCRAM_CREDENTIAL": scram})
    connect_values = {"CORE_DATABASE_HOST": "postgres", "CORE_DATABASE_PORT": "5432", "CORE_DATABASE_USER": "core_cdc",
                      "CORE_DATABASE_PASSWORD": state["core_cdc"], "CORE_DATABASE_NAME": "s2s_core"}
    for prefix in ("CONNECT_", "CONNECT_PRODUCER_", "CONNECT_CONSUMER_", "CONNECT_ADMIN_"):
        connect_values.update({prefix + "SECURITY_PROTOCOL": "SASL_SSL", prefix + "SASL_MECHANISM": "SCRAM-SHA-512",
                               prefix + "SASL_JAAS_CONFIG": jaas, prefix + "SSL_TRUSTSTORE_TYPE": "PEM",
                               prefix + "SSL_TRUSTSTORE_LOCATION": "/etc/kafka-ca/ca.crt"})
    secret("s2s-core-cdc", connect_values)

    pvc("postgres-data", "6Gi")
    deployment("postgres", {"name": "postgres", "image": "postgres:16-alpine",
        "args": ["postgres", "-c", "wal_level=logical", "-c", "max_wal_senders=4", "-c", "max_replication_slots=4",
                 "-c", "max_slot_wal_keep_size=512MB", "-c", "shared_buffers=128MB"],
        "env": [{"name": "PGDATA", "value": "/var/lib/postgresql/data/pgdata"}],
        "envFrom": [{"secretRef": {"name": "s2s-db-admin"}}],
        "volumeMounts": [{"name": "data", "mountPath": "/var/lib/postgresql/data"},
                         {"name": "init", "mountPath": "/docker-entrypoint-initdb.d", "readOnly": True}],
        "readinessProbe": {"exec": {"command": ["pg_isready", "-U", "postgres"]}, "periodSeconds": 5}},
        volumes=[{"name": "data", "persistentVolumeClaim": {"claimName": "postgres-data"}},
                 {"name": "init", "secret": {"secretName": "s2s-db-init"}}], memory="768Mi")
    service("postgres", 5432)
    pvc("redis-data", "1Gi")
    deployment("redis", {"name": "redis", "image": "redis:7-alpine",
        "command": ["sh", "-c", 'exec redis-server --appendonly yes --requirepass "$REDIS_PASSWORD"'],
        "envFrom": [{"secretRef": {"name": "s2s-redis"}}],
        "volumeMounts": [{"name": "data", "mountPath": "/data"}],
        "readinessProbe": {"tcpSocket": {"port": 6379}, "periodSeconds": 5}},
        volumes=[{"name": "data", "persistentVolumeClaim": {"claimName": "redis-data"}}], memory="256Mi")
    service("redis", 6379)
    pvc("kafka-data", "3Gi")
    kafka_mounts = [{"name": "data", "mountPath": "/var/lib/kafka/data"},
                    {"name": "config", "mountPath": "/etc/kafka-config", "readOnly": True}]
    deployment("kafka", {"name": "kafka", "image": "apache/kafka:3.9.1",
        "command": ["/opt/kafka/bin/kafka-server-start.sh", "/etc/kafka-config/server.properties"],
        "env": [{"name": "KAFKA_HEAP_OPTS", "value": "-Xms256m -Xmx512m"}],
        "volumeMounts": kafka_mounts,
        "startupProbe": {"tcpSocket": {"port": 9092}, "periodSeconds": 5, "failureThreshold": 60},
        "readinessProbe": {"tcpSocket": {"port": 9092}, "periodSeconds": 10}},
        volumes=[{"name": "data", "persistentVolumeClaim": {"claimName": "kafka-data"}},
                 {"name": "config", "secret": {"secretName": "s2s-kafka-broker"}}],
        init=[{"name": "format", "image": "apache/kafka:3.9.1", "volumeMounts": kafka_mounts,
               "env": [{"name": key, "valueFrom": {"secretKeyRef": {"name": "s2s-kafka-broker", "key": key}}}
                       for key in ("CLUSTER_ID", "SCRAM_CREDENTIAL")],
               "command": ["sh", "-ec", 'test -f /var/lib/kafka/data/meta.properties || exec /opt/kafka/bin/kafka-storage.sh format --config /etc/kafka-config/server.properties --cluster-id "$CLUSTER_ID" --add-scram "$SCRAM_CREDENTIAL"']}],
        memory="1Gi", fs_group=1000)
    service("kafka", 9092)
    # Cổng điều khiển chỉ dùng nội bộ cho broker, nhưng tên DNS của nhóm đồng thuận
    # phải phân giải tới một endpoint Service có thể truy cập.
    kafka_service = {"apiVersion": "v1", "kind": "Service", "metadata": {"name": "kafka", "namespace": NS},
                     "spec": {"type": "ClusterIP", "selector": {"app": "kafka"}, "publishNotReadyAddresses": True,
                              "ports": [{"name": "broker", "port": 9092}, {"name": "controller", "port": 9093}]}}
    apply(kafka_service)
    deployment("debezium-connect", {"name": "connect", "image": "quay.io/debezium/connect:3.6.2.Final",
        "envFrom": [{"secretRef": {"name": "s2s-core-cdc"}}],
        "env": [{"name": key, "value": value} for key, value in {
            "BOOTSTRAP_SERVERS": "kafka:9092", "GROUP_ID": "s2s-vps-connect", "CONFIG_STORAGE_TOPIC": "s2s.connect.configs",
            "OFFSET_STORAGE_TOPIC": "s2s.connect.offsets", "STATUS_STORAGE_TOPIC": "s2s.connect.status",
            "CONNECT_CONFIG_STORAGE_REPLICATION_FACTOR": "1", "CONNECT_OFFSET_STORAGE_REPLICATION_FACTOR": "1",
            "CONNECT_STATUS_STORAGE_REPLICATION_FACTOR": "1", "CONNECT_OFFSET_STORAGE_PARTITIONS": "1",
            "CONNECT_STATUS_STORAGE_PARTITIONS": "1", "CONNECT_CONFIG_PROVIDERS": "env",
            "CONNECT_CONFIG_PROVIDERS_ENV_CLASS": "org.apache.kafka.common.config.provider.EnvVarConfigProvider",
            "KAFKA_HEAP_OPTS": "-Xms128m -Xmx512m", "CONNECT_PLUGIN_PATH": "/kafka/connect"}.items()],
        "volumeMounts": [{"name": "ca", "mountPath": "/etc/kafka-ca", "readOnly": True}],
        "startupProbe": {"httpGet": {"path": "/connectors", "port": 8083}, "periodSeconds": 5, "failureThreshold": 60},
        "readinessProbe": {"httpGet": {"path": "/connectors", "port": 8083}, "periodSeconds": 10}},
        volumes=[{"name": "ca", "secret": {"secretName": "s2s-kafka-ca"}}], memory="1Gi")
    service("debezium-connect", 8083)
    print(json.dumps({"data_services_applied": True, "credentials_printed": False}))


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print(json.dumps({"error_type": type(error).__name__, "detail": "Data bootstrap failed; sensitive output suppressed"}))
        sys.exit(1)
