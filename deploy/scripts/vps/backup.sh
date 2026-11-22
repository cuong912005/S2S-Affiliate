#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
test -f /opt/s2s/bootstrap/managed-host
test -s /opt/s2s/bootstrap/backup-recipient.txt
exec 9>/run/lock/s2s-backup.lock
flock -w 300 9
task_database_bytes=$(k3s kubectl -n s2s-vps exec deployment/postgres -- psql -U postgres -d postgres -Atc "select sum(pg_database_size(datname)) from pg_database where datname in ('s2s_core','s2s_fraud')")
task_free_bytes=$(df -Pk /opt/s2s/backups | awk 'NR==2 {print $4 * 1024}')
awk -v free="$task_free_bytes" -v required="$task_database_bytes" 'BEGIN {exit !(free > 2 * required + 536870912)}'
task_work=$(mktemp -d /opt/s2s/private/backup-work.XXXXXXXX)
case "$task_work" in /opt/s2s/private/backup-work.*) ;; *) exit 30 ;; esac
trap 'rm -rf -- "$task_work"' EXIT
task_stamp=$(date -u +%Y%m%dT%H%M%SZ)
task_archive="/opt/s2s/backups/s2s-$task_stamp.tar.gz.age"
for database in s2s_core s2s_fraud; do
  k3s kubectl -n s2s-vps exec deployment/postgres -- pg_dump -U postgres -d "$database" -Fc > "$task_work/$database.dump"
done
k3s kubectl -n s2s-vps exec deployment/postgres -- pg_dumpall -U postgres --globals-only > "$task_work/roles.sql"
k3s kubectl -n s2s-vps get secrets -o json > "$task_work/application-secrets.json"
k3s kubectl -n argocd get secrets -o json > "$task_work/argocd-secrets.json"
k3s kubectl -n s2s-vps get deployment,service,pvc -o json > "$task_work/workloads.json"
k3s kubectl -n argocd get application,appproject -o json > "$task_work/gitops.json"
cp /var/lib/rancher/k3s/server/token "$task_work/k3s-token"
cp /etc/rancher/k3s/config.yaml "$task_work/k3s-config.yaml"
cp /opt/s2s/private/data-bootstrap.json "$task_work/data-bootstrap.json"
cp /opt/s2s/private/kafka-tls.json "$task_work/kafka-tls.json"
if test -f /opt/s2s/private/application-admin.json; then
  cp /opt/s2s/private/application-admin.json "$task_work/application-admin.json"
fi
python3 - "$task_work" <<'PY'
import json, pathlib, sqlite3, sys
work = pathlib.Path(sys.argv[1])
source = sqlite3.connect('file:/var/lib/rancher/k3s/server/db/state.db?mode=ro', uri=True, timeout=30)
target = sqlite3.connect(work / 'k3s-state.db')
with target:
    source.backup(target)
target.close()
source.close()
(work / 'backup-manifest.json').write_text(json.dumps({
    'databaseFormat': 'PostgreSQL custom dump',
    'coverage': ['Core database', 'Fraud database', 'roles', 'Kubernetes Secrets', 'K3s SQLite and token', 'bootstrap configuration'],
    'limitations': ['No coordinated cross-database recovery point', 'Kafka log and file/object volumes require a separate consistent recovery procedure'],
}, indent=2))
PY
tar -C "$task_work" -czf - . | age -r "$(cat /opt/s2s/bootstrap/backup-recipient.txt)" -o "$task_archive"
sha256sum "$task_archive" > "$task_archive.sha256"
printf '%s\n' 'Encrypted database and control-plane backup completed.'
