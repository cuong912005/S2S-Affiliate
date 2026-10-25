"""Exercise local staging only. Records evidence, never prints credential values."""
import argparse
from datetime import datetime, timezone
import json
from pathlib import Path
import subprocess
import time

ROOT = Path(__file__).resolve().parents[2]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--kubeconfig", default="artifacts/staging/kubeconfig")
    parser.add_argument("--helm", default="artifacts/deploy-tools/helm/windows-amd64/helm.exe")
    parser.add_argument("--restore-only", action="store_true")
    args = parser.parse_args()
    kube = ["kubectl", "--kubeconfig", args.kubeconfig]
    ns = "s2s-staging"
    evidence = {"time": datetime.now(timezone.utc).isoformat(), "environment": "local-kind", "checks": {}}
    output = ROOT / "artifacts/staging"
    output.mkdir(parents=True, exist_ok=True)
    if args.restore_only:
        evidence = json.loads((output / "drill-results.json").read_text())

    def command(argv, input=None, ok=True):
        result = subprocess.run(argv, cwd=ROOT, capture_output=True, text=True, input=input)
        if ok and result.returncode:
            raise RuntimeError(f"Command failed: {argv[0]} {argv[1]}: {result.stderr[-1200:]}")
        return result

    def k(*argv, **kw):
        return command([*kube, *argv], **kw)

    def sql(db, statement):
        return k("-n", ns, "exec", "deployment/postgres", "--",
                 "psql", "-U", "postgres", "-d", db, "-At", "-v", "ON_ERROR_STOP=1",
                 "-c", statement).stdout.strip()

    def helm(*argv, ok=True):
        return command([args.helm, *argv, "--kubeconfig", args.kubeconfig, "-n", ns], ok=ok)

    def save():
        (output / "drill-results.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")

    try:
        if k("config", "current-context").stdout.strip() != "kind-s2s-staging":
            raise SystemExit("Recovery drills are restricted to kind-s2s-staging")
        checks = evidence["checks"]
        if args.restore_only:
            restore_backups(k, sql, ns, output)
            checks["coreAndFraudBackupRestoredToSeparateDatabases"] = True
            evidence["helmHistory"] = json.loads(helm("history", "s2s", "-o", "json").stdout)
            evidence["result"] = "passed"
            save()
            print("Core/Fraud backup restore: passed", flush=True)
            return
        for db, expected in (("s2s_core", 25), ("s2s_fraud", 3)):
            assert int(sql(db, 'select count(*) from "schema".migration_history')) == expected
            sql(db, "create table if not exists public.staging_release_probe(id integer primary key, marker text); "
                    "insert into public.staging_release_probe values (1, 'before-upgrade') on conflict(id) do nothing;")
        checks["coreAndFraudMigrations"] = True
        checks["separateRuntimeCredentials"] = all(
            sql(db, f"select has_schema_privilege('{role}', 'public', 'CREATE')") == "f"
            for db, role in (("s2s_core", "core_runtime"), ("s2s_fraud", "fraud_runtime"))
        )
        assert checks["separateRuntimeCredentials"]
        # Run a new migration that creates a table and then fails inside the same transaction.
        test = yaml_objects_for_failed_migration(ns)
        k("-n", ns, "delete", "job", "migration-failure-drill", "--ignore-not-found", "--wait=true")
        k("apply", "-f", "-", input=json.dumps({"apiVersion": "v1", "kind": "List", "items": test}))
        k("-n", ns, "wait", "--for=condition=failed", "job/migration-failure-drill", "--timeout=90s")
        assert sql("s2s_core", "select to_regclass('public.staging_failed_migration_probe') is null") == "t"
        assert sql("s2s_core", 'select count(*) from "schema".migration_history where version like \'9000%\'') == "0"
        checks["failedMigrationTransactionRolledBack"] = True
        save()
        print("Migration failure: rolled back DDL and history", flush=True)

        # Successful upgrade, followed by a deliberately unavailable image and atomic rollback.
        release_args = ["s2s", "deploy/helm/s2s-affiliate", "-f", "deploy/staging/values-local.yaml"]
        before = json.loads(helm("history", "s2s", "-o", "json").stdout)
        good_revision = str(next(item["revision"] for item in reversed(before) if item["status"] == "deployed"))
        helm("upgrade", *release_args, "--set-string", "workloads.gateway.env[0].name=STAGING_RELEASE",
             "--set-string", "workloads.gateway.env[0].value=upgrade-verified", "--wait", "--timeout", "180s")
        checks["successfulUpgrade"] = True
        failed = helm("upgrade", *release_args, "--set-string", "imageTags.gateway=missing-for-rollback-drill",
                      "--atomic", "--wait", "--timeout", "60s", ok=False)
        assert failed.returncode != 0
        current = json.loads(k("-n", ns, "get", "deployment", "gateway", "-o", "json").stdout)
        assert current["spec"]["template"]["spec"]["containers"][0]["image"] == "local/s2s/gateway:staging"
        k("-n", ns, "rollout", "status", "deployment/gateway", "--timeout=120s")
        checks["failedUpgradeAutomaticallyRolledBack"] = True
        helm("rollback", "s2s", good_revision, "--wait", "--timeout", "180s")
        checks["explicitRollbackToPreviousRelease"] = True
        for db in ("s2s_core", "s2s_fraud"):
            assert sql(db, "select marker from public.staging_release_probe where id=1") == "before-upgrade"
        checks["dataSurvivedUpgradeAndRollback"] = True
        save()
        print("Upgrade/automatic rollback/explicit rollback: passed", flush=True)

        # Restore to new databases; never overwrite the source databases.
        restore_backups(k, sql, ns, output)
        checks["coreAndFraudBackupRestoredToSeparateDatabases"] = True
        evidence["helmHistory"] = json.loads(helm("history", "s2s", "-o", "json").stdout)
        evidence["result"] = "passed"
        save()
        print("Core/Fraud backup restore: passed", flush=True)
    except Exception:
        evidence["result"] = "failed"
        save()
        raise


def restore_backups(k, sql, ns, output):
    stamp = str(int(time.time()))
    for db in ("s2s_core", "s2s_fraud"):
        clone = f"{db}_restore_{stamp}"
        remote = f"/tmp/{db}-{stamp}.dump"
        k("-n", ns, "exec", "deployment/postgres", "--", "pg_dump", "-U", "postgres", "-d", db, "-Fc", "-f", remote)
        k("-n", ns, "exec", "deployment/postgres", "--", "createdb", "-U", "postgres", clone)
        k("-n", ns, "exec", "deployment/postgres", "--", "pg_restore", "-U", "postgres",
          "--no-owner", "--no-privileges", "-d", clone, remote)
        assert sql(clone, "select marker from public.staging_release_probe where id=1") == "before-upgrade"
        assert sql(clone, 'select count(*) from "schema".migration_history') == sql(db, 'select count(*) from "schema".migration_history')
        pod = json.loads(k("-n", ns, "get", "pods", "-l", "app=postgres", "-o", "json").stdout)["items"][0]["metadata"]["name"]
        # kubectl cp treats a Windows drive colon as a remote spec; use a relative path.
        destination = Path("artifacts/staging") / f"{db}-{stamp}.dump"
        k("-n", ns, "cp", f"{pod}:{remote}", str(destination))


def yaml_objects_for_failed_migration(namespace):
    return [
        {"apiVersion": "v1", "kind": "ConfigMap", "metadata": {"name": "migration-failure-drill", "namespace": namespace},
         "data": {"9000__controlled_failure.sql": "create table public.staging_failed_migration_probe(id integer);\nselect 1/0;"}},
        {"apiVersion": "batch/v1", "kind": "Job", "metadata": {"name": "migration-failure-drill", "namespace": namespace},
         "spec": {"backoffLimit": 0, "activeDeadlineSeconds": 60, "template": {"spec": {
             "restartPolicy": "Never", "serviceAccountName": "business-migration", "automountServiceAccountToken": False,
             "securityContext": {"runAsNonRoot": True, "runAsUser": 10001},
             "containers": [{"name": "migrator", "image": "local/s2s/business-migration:staging",
                             "env": [{"name": "MIGRATIONS_PATH", "value": "/failure"},
                                     {"name": "MIGRATOR_CONNECTION_STRING", "valueFrom": {"secretKeyRef": {
                                         "name": "s2s-core-migration", "key": "MIGRATOR_CONNECTION_STRING"}}}],
                             "volumeMounts": [{"name": "failure", "mountPath": "/failure", "readOnly": True}]}],
             "volumes": [{"name": "failure", "configMap": {"name": "migration-failure-drill"}}]}}}}
    ]


if __name__ == "__main__":
    main()
