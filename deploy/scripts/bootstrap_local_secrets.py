"""Create random local-only credentials directly in Kubernetes; never print them."""
import argparse
import base64
import json
import secrets
import subprocess


def run(kubeconfig, *args, input=None):
    return subprocess.run(
        ["kubectl", "--kubeconfig", kubeconfig, *args], input=input,
        capture_output=True, text=True, check=True,
    ).stdout


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--kubeconfig", default="artifacts/staging/kubeconfig")
    parser.add_argument("--namespace", default="s2s-staging")
    args = parser.parse_args()
    config, namespace = args.kubeconfig, args.namespace
    context = run(config, "config", "current-context").strip()
    if context != "kind-s2s-staging" or namespace != "s2s-staging":
        raise SystemExit("This bootstrap only supports the isolated kind-s2s-staging context/namespace")
    run(config, "apply", "-f", "-", input=json.dumps(
        {"apiVersion": "v1", "kind": "Namespace", "metadata": {"name": namespace}}))
    if run(config, "-n", namespace, "get", "secret", "s2s-db-admin", "--ignore-not-found", "-o", "name").strip():
        print("Existing local credentials retained")
        return
    passwords = {name: secrets.token_hex(24) for name in (
        "postgres", "core_migrator", "core_runtime", "fraud_migrator", "fraud_runtime", "redis")}
    sql = []
    for name in ("core_migrator", "core_runtime", "fraud_migrator", "fraud_runtime"):
        sql.append(f"CREATE ROLE {name} LOGIN PASSWORD '{passwords[name]}';")
    for db, prefix in (("s2s_core", "core"), ("s2s_fraud", "fraud")):
        sql.extend([
            f"CREATE DATABASE {db} OWNER {prefix}_migrator;",
            f"GRANT CONNECT ON DATABASE {db} TO {prefix}_runtime;",
            f"\\connect {db}",
            f"ALTER SCHEMA public OWNER TO {prefix}_migrator;",
            f"GRANT USAGE ON SCHEMA public TO {prefix}_runtime;",
            f"ALTER DEFAULT PRIVILEGES FOR ROLE {prefix}_migrator IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {prefix}_runtime;",
            f"ALTER DEFAULT PRIVILEGES FOR ROLE {prefix}_migrator IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO {prefix}_runtime;",
        ])
    def connection(db, user):
        return f"Host=postgres;Port=5432;Database={db};Username={user};Password={passwords[user]}"
    values = {
        "s2s-db-admin": {"POSTGRES_PASSWORD": passwords["postgres"]},
        "s2s-db-init": {"init.sql": "\n".join(sql)},
        "s2s-core-runtime": {"ConnectionStrings__CoreDatabase": connection("s2s_core", "core_runtime")},
        "s2s-fraud-runtime": {
            "DATABASE_URL": f"postgresql://fraud_runtime:{passwords['fraud_runtime']}@postgres:5432/s2s_fraud",
            "FRAUD_HASH_SALT": secrets.token_hex(32),
        },
        "s2s-core-migration": {"MIGRATOR_CONNECTION_STRING": connection("s2s_core", "core_migrator")},
        "s2s-fraud-migration": {"MIGRATOR_CONNECTION_STRING": connection("s2s_fraud", "fraud_migrator")},
        "s2s-jwt": {"Jwt__Secret": secrets.token_hex(48)},
        "s2s-redis": {
            "REDIS_PASSWORD": passwords["redis"],
            "ConnectionStrings__Redis": f"redis:6379,password={passwords['redis']},abortConnect=false",
            "REDIS_URL": f"redis://:{passwords['redis']}@redis:6379/1",
        },
        "s2s-kafka": {},
    }
    items = [{"apiVersion": "v1", "kind": "Secret",
              "metadata": {"name": name, "namespace": namespace}, "type": "Opaque",
              "data": {k: base64.b64encode(v.encode()).decode() for k, v in content.items()}}
             for name, content in values.items()]
    run(config, "apply", "-f", "-", input=json.dumps({"apiVersion": "v1", "kind": "List", "items": items}))
    print(f"Created {len(items)} local secrets; credentials were not printed or written to files")


if __name__ == "__main__":
    main()
