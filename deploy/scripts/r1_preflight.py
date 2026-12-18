"""Backup staging and rehearse immutable migrations on restored databases."""
import argparse
import base64
from datetime import datetime, timezone
import hashlib
import json
import time
from r1_common import ROOT, OUT, NS, guard, kube, sql, save

SNAPSHOT = """select json_build_object(
 'users',(select count(*) from users), 'campaigns',(select count(*) from campaigns),
 'links',(select count(*) from tracking_links),'clicks',(select count(*) from clicks),
 'conversions',(select count(*) from conversions),'invoices',(select count(*) from invoices),
 'invoiceLines',(select count(*) from invoice_lines),
 'moneyDigest',(select md5(coalesce(string_agg(id::text||':'||order_amount::text||':'||commission_amount::text||':'||status::text,',' order by id),'')) from conversions),
 'invoiceDigest',(select md5(coalesce(string_agg(id::text||':'||total_amount::text||':'||status::text,',' order by id),'')) from invoices))::text;"""

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--image", default="local/s2s/business-migration:r1-preflight")
    args = parser.parse_args()
    guard()
    stamp = str(int(time.time()))
    evidence = {"time": datetime.now(timezone.utc).isoformat(), "context": "kind-s2s-staging", "checks": {}}
    deployments = json.loads(kube("-n", NS, "get", "deployments", "-o", "json").stdout)
    evidence["beforeImages"] = {d["metadata"]["name"]:d["spec"]["template"]["spec"]["containers"][0]["image"] for d in deployments["items"]}
    evidence["beforeCore"] = json.loads(sql("s2s_core", SNAPSHOT))
    evidence["beforeHistory"] = {}
    backups = OUT / "private-backups"
    backups.mkdir(parents=True, exist_ok=True)
    pod = json.loads(kube("-n", NS, "get", "pods", "-l", "app=postgres", "-o", "json").stdout)["items"][0]["metadata"]["name"]
    for kind in ("core", "fraud"):
        db, clone = f"s2s_{kind}", f"s2s_r1_{kind}_{stamp}"
        remote = f"/tmp/{db}-r1-{stamp}.dump"
        evidence["beforeHistory"][kind] = int(sql(db, 'select count(*) from "schema".migration_history;'))
        kube("-n", NS, "exec", "deployment/postgres", "--", "pg_dump", "-U", "postgres", "-d", db, "-Fc", "-f", remote)
        destination = backups/f"{db}-{stamp}.dump"
        kube("-n", NS, "cp", f"{pod}:{remote}", str(destination.relative_to(ROOT)))
        kube("-n", NS, "exec", "deployment/postgres", "--", "createdb", "-U", "postgres", "-O", f"{kind}_migrator", clone)
        kube("-n", NS, "exec", "deployment/postgres", "--", "pg_restore", "-U", "postgres", "--role", f"{kind}_migrator", "--no-owner", "--no-privileges", "-d", clone, remote)
        evidence[kind] = {"clone": clone, "backup": str(destination.relative_to(ROOT)), "backupSha256": hashlib.sha256(destination.read_bytes()).hexdigest()}
    evidence["checks"]["backupsRestoredIntoSeparateDatabases"] = True
    evidence["checks"]["coreMoneyAndInvoiceSnapshotRestored"] = json.loads(sql(evidence['core']['clone'], SNAPSHOT)) == evidence["beforeCore"]
    save("preflight.json", evidence)
    # Thông tin xác thực chỉ đi qua bộ nhớ và luồng nhập chuẩn khi tạo Kubernetes Secret.
    secret = {"apiVersion":"v1","kind":"Secret","metadata":{"name":"r1-rehearsal","namespace":NS},"stringData":{}}
    for kind in ("core", "fraud"):
        current = json.loads(kube("-n", NS, "get", "secret", f"s2s-{kind}-migration", "-o", "json").stdout)
        value = base64.b64decode(current['data']['MIGRATOR_CONNECTION_STRING']).decode()
        secret['stringData'][kind] = value.replace(f"Database=s2s_{kind}", f"Database={evidence[kind]['clone']}")
        assert secret['stringData'][kind] != value
    kube("apply", "--server-side", "--field-manager=r1-preflight", "-f", "-", data=json.dumps(secret))
    for kind in ("core", "fraud"):
        for attempt in (1, 2):
            name = f"r1-rehearsal-{kind}-{attempt}"
            kube("-n", NS, "delete", "job", name, "--ignore-not-found", "--wait=true")
            job = {"apiVersion":"batch/v1","kind":"Job","metadata":{"name":name,"namespace":NS},"spec":{"backoffLimit":0,"activeDeadlineSeconds":180,"template":{"spec":{"restartPolicy":"Never","containers":[{"name":"migrator","image":args.image,"imagePullPolicy":"IfNotPresent","env":[{"name":"MIGRATOR_CONNECTION_STRING","valueFrom":{"secretKeyRef":{"name":"r1-rehearsal","key":kind}}},{"name":"MIGRATIONS_PATH","value":"/app/migrations/"+("versions" if kind=='core' else 'fraud')}]}]}}}}
            kube("apply", "-f", "-", data=json.dumps(job))
            result = kube("-n", NS, "wait", "--for=condition=complete", f"job/{name}", "--timeout=180s", check=False, timeout=200)
            log = kube("-n", NS, "logs", f"job/{name}").stdout
            (OUT/f"rehearsal-{kind}-{attempt}.log").write_text(log,encoding='utf-8')
            if result.returncode: raise RuntimeError(f"{name} failed; see saved migration log")
            if attempt == 2: assert not any(line.startswith('APPLY ') for line in log.splitlines())
        evidence['checks'][kind+'MigrationAndChecksumRerun'] = True
    evidence['checks']['existingMoneyAndInvoicesUnchanged'] = json.loads(sql(evidence['core']['clone'], SNAPSHOT)) == evidence['beforeCore']
    evidence['checks']['sourceDatabasesUnchanged'] = json.loads(sql('s2s_core', SNAPSHOT)) == evidence['beforeCore']
    assert all(evidence['checks'].values())
    evidence['result'] = 'passed'
    save('preflight.json', evidence)
    kube('-n',NS,'delete','secret','r1-rehearsal')
    print(json.dumps({'result':'passed','checks':evidence['checks']}))

if __name__ == '__main__': main()
