# Docker, CI/CD va van hanh

## Docker Compose local

Khoi dong dependency va service:

```powershell
docker compose -f deploy\docker\docker-compose.yml up -d
```

Port local:

| Service | URL |
|---|---|
| Tracking API | `http://localhost:8081` |
| Postback API | `http://localhost:8082` |
| Management API | `http://localhost:8083` |
| Dashboard API | `http://localhost:8084` |
| Fraud API | `http://localhost:8088` |
| Debezium Connect | `http://localhost:8085` |
| MinIO | `http://localhost:9001` |
| Kibana | `http://localhost:5601` |
| Logstash HTTP input | `http://localhost:5000` |
| Grafana | `http://localhost:3000` |

Local Compose van giu `postgres-core-init` de tao nhanh database va seed demo. Production
khong dung init container nay: image `business-migration` chay migrator .NET voi
`deploy/migrations/versions`, co checksum, advisory lock va fail-fast contract.
Chi tiet luong PreSync/Argo CD va bo helper strict xem `deploy/MIGRATIONS.md`.

## Transactional Outbox voi Debezium

PostgreSQL Core chay voi `wal_level=logical`. Service `debezium-connect` dung PostgreSQL connector va Outbox Event Router de doc cac ban ghi `INSERT` tu WAL cua `outbox_messages`; `debezium-init` dang ky/cap nhat connector `core-outbox` qua REST. Topic, message key va JSON payload lan luot lay tu `topic`, `message_key`, `payload_json`, vi vay consumer hien tai khong can doi contract.

Management API chi ghi event append-only trong cung transaction nghiep vu, khong con background service polling database. `Core.Report.Worker` van can thiet, nhung chi consume cac topic Kafka va xu ly idempotent theo `event_id`.

Kiem tra connector local:

```powershell
Invoke-RestMethod http://localhost:8085/connectors/core-outbox/status
docker compose -f deploy/docker/docker-compose.yml logs debezium-connect debezium-init
```

Khi dua len production:

- Bat logical replication va cap quyen `REPLICATION`, `SELECT` tren `outbox_messages`, cung quyen publication phu hop cho tai khoan Debezium.
- Giu `slot.name` va `publication.name` on dinh; khong dung chung replication slot cho hai connector.
- Theo doi replication slot/WAL lag. Khi connector dung lau, PostgreSQL van giu WAL can cho slot va co the tang dung luong dia.
- Consumer phai idempotent. Snapshot dau tien co the phat lai event da ton tai; `processed_integration_events` ngan Report Worker ap dung trung.
- Dat chinh sach retention cho `outbox_messages` sau khi da xac nhan offset/consumer lag; khong update ban ghi outbox vi Event Router chi ky vong thao tac `INSERT`.

## Logging va ELK local

Docker Compose tu dong cau hinh pipeline `NLog -> Logstash -> Elasticsearch` va import dashboard Kibana. Cac log co cac truong `service.name`, `service.environment`, `level`, `logger`, `traceId`, `message`; queue-monitor co them `logType`, `action`, `success`, `duration`.

Khoi dong rieng ELK:

```powershell
docker compose -f deploy\docker\docker-compose.yml up -d elasticsearch elasticsearch-init logstash kibana kibana-init
```

Kiem tra pipeline va gui mot log smoke-test:

```powershell
Invoke-RestMethod http://localhost:9200/_cluster/health
Invoke-RestMethod -Method Post -ContentType application/json -Uri http://localhost:5000 -Body '{"@timestamp":"2026-01-01T00:00:00Z","service":{"name":"local-smoke-test","environment":"Development"},"level":"Info","logger":"smoke-test","message":"ELK pipeline is ready"}'
Invoke-RestMethod 'http://localhost:9200/s2s-logs-*/_search?q=service.name:local-smoke-test'
```

Mo `http://localhost:5601/app/dashboards#/view/s2s-local-logging`. Dashboard **S2S Local Logging** tu lam moi moi 10 giay va mac dinh hien thi 24 gio gan nhat. Neu thay doi saved objects, chay lai `kibana-init` bang `docker compose ... run --rm kibana-init`.

## Jenkins CI

Pipeline o `deploy/jenkins/Jenkinsfile` gom:

1. Restore.
2. Build Release.
3. Test .NET va compile Python.
4. Build image tung artifact.
5. Build va push image `business-migration` cung version voi cac service.
6. Push image len registry.

Can tao credential Jenkins:

- `container-registry-url`
- `container-registry-credentials`

## Kubernetes va Helm

Manifest thuan nam o `deploy/k8s`.
Helm chart nam o `deploy/helm/s2s-affiliate`.

Deploy Helm:

```powershell
helm upgrade --install s2s-affiliate deploy\helm\s2s-affiliate -n s2s-affiliate --create-namespace
```

## Argo CD

Application mau nam o `deploy/argocd/s2s-affiliate-app.yaml`.

Can sua:

- `repoURL`
- image registry/tag trong `values.yaml`
- secret production

## Ghi chu van hanh

- Secret khong commit gia tri production.
- Migration nen chay bang job rieng trong pipeline hoac init job Kubernetes.
- Kafka topic co the tao bang `kafka-init` local hoac init container tren cluster.
- Log ghi stdout de Docker/Kubernetes thu gom vao Elasticsearch.

## Runbook doi soat import

Luong binh thuong la `UploadPending -> Uploaded -> ReadQueued -> Reading -> Validated -> CompareQueued -> Comparing -> Completed`. API va worker dung chung private volume `reconciliation_objects`; tren Kubernetes PVC phai ho tro `ReadWriteMany`. UI khong duoc nhap object key va file chi duoc tai qua endpoint co JWT/tenant scope.

Hai consumer group la `s2s-core-reconciliation-read` va `s2s-core-reconciliation-compare`; topic lenh tuong ung la `reconciliation.read.requested` va `reconciliation.compare.requested`. Theo doi Kafka consumer lag cung cac metric worker tai `:9091/metrics`: `reconciliation_read_jobs_total`, `reconciliation_compare_jobs_total`, `reconciliation_rows_read_total`, `reconciliation_items_compared_total` va tong thoi gian xu ly.

Khi phien `Failed`, xem `error_code`/`error_message` an toan tren status API va log theo `reconciliationId`, `taskId`. Loi file/schema can sua file roi tao phien moi; loi ha tang co the goi `POST /api/v1/reconciliations/{id}/retry`. Khong sua stage truc tiep trong database. Lenh da commit outbox nhung chua chay thi kiem tra Debezium, topic va consumer lag; message trung duoc chan bang compare-and-set tren stage/task. Worker cap nhat heartbeat theo batch; lease im lang qua `Reconciliation__LeaseTimeoutMinutes` (mac dinh 30) duoc chuyen sang `Failed` voi ma `lease_timeout` de retry an toan.

Co the huy cac phase chua bat dau bang `POST /api/v1/reconciliations/{id}/cancel`. `Completed` la immutable va doi soat khong tu dong cap nhat conversion. File nguon/ket qua het han sau `Reconciliation__RetentionDays` (mac dinh 90); worker xoa object theo batch moi 24 gio va bo download key. Dat `0` de tat cleanup khi can dieu tra su co, sau do bat lai voi retention da duoc phe duyet.

Neu can khoi phuc: sua dependency gay loi, khoi dong lai Debezium va `core-reconciliation-worker`, sau do retry phien `Failed`. Topic `reconciliation.failed` dung cho canh bao nghiep vu; moi job that bai cuoi cung cung ghi metadata an toan vao `reconciliation.dead-letter` de van hanh dieu tra/replay. Khong dua noi dung dong Excel, object key day du hay URL download vao log/ticket.
