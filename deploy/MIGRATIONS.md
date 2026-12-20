# Database migrations và GitOps

Google OAuth: version `0033__oauth_identities.sql` include
`database/032_oauth_identities.sql`, bổ sung `user_external_identities` và
`oauth_login_tickets`. Xem [hướng dẫn cấu hình Google](../docs/GOOGLE_OAUTH.md).

Báo cáo doanh thu dùng version `0034__revenue_report_read_model.sql`, include
`database/033_revenue_report_read_model.sql`. Migration tạo các bảng báo cáo
cấp đơn/dòng hàng và hàng đợi `report_order_pending`. Đơn lịch sử được đưa vào
hàng đợi để Report Worker chiếu lại sau khi triển khai; theo dõi số mục chờ,
thời điểm chờ lâu nhất và số mục đang thử lại. Các view báo cáo đọc hệ thống
bảng báo cáo mới ngay sau migration.

## Luồng triển khai

```text
developer push
  -> GitHub Actions: restore/build/test
  -> build immutable images (commit SHA)
  -> push registry
  -> commit imageTags vào GitOps repo
  -> Argo CD Image Updater phát hiện tag
  -> Argo CD sync
  -> PreSync Job: business-migration
  -> PostgreSQL migrations
  -> Deployment/worker
```

`deploy/helm/s2s-affiliate/templates/migration-job.yaml` là Argo CD `PreSync` hook,
được chạy trước các Deployment. Job dùng image riêng
`registry/.../s2s/business-migration:<commit-sha>` và chỉ thành công khi toàn bộ
migration hoàn tất.

Core và Fraud có Job riêng, cùng image migrator, chạy bằng Helm
`pre-install,pre-upgrade` hoặc Argo `PreSync`. ServiceAccount migrator ở wave
`-20`, Job ở wave `-10`. App chart không tạo Secret: phải bootstrap
`deploy/helm/s2s-secrets` và chờ Secret Ready trước khi cài/sync app.
Mỗi Job chỉ đọc Secret migration của DB tương ứng, key
`MIGRATOR_CONNECTION_STRING`; runtime dùng credential riêng.
Fraud versions nằm trong `deploy/migrations/fraud`, không include seed demo.
Xem [runbook hiện hành](../docs/DEPLOYMENT_RUNBOOK.md).

## Layout và thứ tự version

Các file trong `deploy/migrations/versions` được sort theo tên tăng dần:

- `0000__schema_toolkit.sql`: cài bộ helper strict và bảng audit.
- `0001` đến `0017`: baseline các schema SQL hiện hữu. Các dòng `@include` được
  migrator mở rộng trong container, không dùng lệnh `psql` meta-command.
- `0009` và `0010` cố ý không seed dữ liệu demo; seed chỉ dành cho Docker Compose
  local.
- `0018`: ví dụ contract strict kiểm tra lại các cột conversion bằng
  `schema.add_column`; nếu database drift, Job dừng ngay.
- `0021`: tạo các bảng `notifications`, `notification_rules` và
  `notification_consumer_inbox` trong Core Database dùng chung.

`schema.migration_history` lưu checksum SHA-256. Một version đã apply mà bị sửa
nội dung sẽ làm Job fail ngay; hãy tạo version mới thay vì sửa migration cũ.
Mỗi migration chạy trong transaction riêng và dùng `pg_advisory_xact_lock`, vì vậy
hai Job chạy đồng thời không thể cùng thay đổi schema.

## Bộ helper PostgreSQL

`0000__schema_toolkit.sql` cung cấp:

```sql
schema.add_column(schema, table, column, type, nullable, default)
schema.alter_column_type(schema, table, column, expected_type, new_type, using)
schema.set_column_nullable(schema, table, column, expected_nullable, nullable)
schema.set_column_default(schema, table, column, expected_default, default)
schema.drop_column(schema, table, column, expected_type)
schema.create_index(schema, table, index, columns, unique, concurrently)
schema.drop_index(schema, index, expected_table)
schema.add_primary_key(schema, table, constraint, columns)
schema.add_unique_constraint(schema, table, constraint, columns)
schema.add_foreign_key_not_valid(schema, table, constraint, columns, target_schema, target_table, target_columns)
schema.validate_constraint(schema, table, constraint)
schema.add_check_constraint(schema, table, constraint, expression)
schema.drop_constraint(schema, table, constraint, expected_type)
```

Mọi helper đều thực hiện cùng một chuỗi:

```text
validate identifier/expression
  -> inspect pg_catalog
  -> compare current schema với contract
  -> check safety (null rows, table kind, explicit USING)
  -> pg_advisory_xact_lock
  -> execute DDL
  -> verify pg_catalog
  -> write schema.ddl_audit
```

Không có chế độ “sửa cho đúng desired state”. Ví dụ `amount` đang là
`varchar(100)` nhưng migration khai báo `bigint` sẽ bị từ chối. Muốn đổi type,
developer phải khai báo đúng type hiện tại và một `USING` expression tường minh;
nếu contract không khớp thì migration fail-fast để điều tra.

## Chạy local

Migration `0023__invoice_currency.sql` thêm currency cho invoice/line, backfill từ conversion,
và đổi unique index thành Publisher + kỳ + currency cho hóa đơn chưa hủy.
Migration dừng nếu một hóa đơn cũ có nhiều currency; cần đối chiếu dữ liệu đó trước khi chạy lại.
Chi tiết quy tắc giao dịch và thứ tự cập nhật dịch vụ tại
[AUTHORIZATION_AND_INVOICE_INTEGRITY.md](../docs/AUTHORIZATION_AND_INVOICE_INTEGRITY.md).

Migration `0024__f0_tracking_delivery.sql` include `023_f0_tracking_delivery.sql`:
thêm source/SubId snapshot cho click và fingerprint đầu vào postback cho conversion,
đồng bộ read views; không backfill nguồn hoặc payload không biết của dữ liệu cũ.
Apply migration trước khi cập nhật Tracking/Postback/Management API và frontend;
Debezium Core outbox phải hoạt động để chuyển tiếp `click.received`/`conversion.created`.
Chi tiết tương thích, rollback và kết quả kiểm thử tại [F0 implementation results](../docs/F0_IMPLEMENTATION_RESULTS_2026-11-01.md).

Đợt F1–F3 thêm ba version theo thứ tự:

- `0025__campaign_participation.sql` / init `024`: immutable campaign terms,
  application/membership và command idempotency; backfill Active/Legacy từ link
  còn hiệu lực, campaign cũ giữ Open. Kiểm tra số lượng membership trước khi
  deploy Tracking/Management mới; membership suspension có hiệu lực tại business.
- `0026__publisher_conversion_audit.sql` / init `025`: public history append-only,
  trigger cùng transaction cho conversion/invoice, read view và audit indexes.
  Legacy chỉ có snapshot trạng thái đã biết và cờ lịch sử không đầy đủ.
- `0027__integration_sandbox.sql` / init `026`: session/credential sandbox,
  sandbox click/order và postback attempt log; không backfill hay thay state production.

Chạy migration trước app. Cập nhật Management, Tracking, Postback và Notification
Service tương thích trước frontend; refresh/login lại để JWT nhận permission mới.
Retention sandbox/log chỉ đăng ký ở Management API, chạy mỗi giờ, mặc định 30 ngày.
Rollback app phải giữ enforcement đối với membership đã suspend và giữ public history;
không drop dữ liệu mới hoặc trở về app bỏ qua suspension. Không thay HMAC/window/commission
policy của F0 trong đợt này. Xem [kết quả F1–F3](../docs/F123_IMPLEMENTATION_RESULTS_2026-11-01.md).

Đợt F4–F6 bổ sung:

- Core `0028__reconciliation_resolutions.sql` / init `027`: version snapshot trên
  compare item, immutable completed comparison và resolution theo dòng; dữ liệu cũ
  thiếu version cần compare mới trước khi apply tiền, không backfill version hiện tại.
- Core `0029__report_csv_export.sql` / init `028`: metadata CSV private, asOf,
  token lease/fencing, expiry và retry. Task export legacy không có metadata không
  được dùng ResultUrl để tải; tạo task mới.
- Core `0030__disputes_fraud_bridge.sql` / init `029`: case/message/evidence,
  hold/deadline, decision application và inbox Fraud command.
- Fraud `0004__review_commands.sql` / init `fraud/013_review_commands.sql`:
  durable review command/delivery/application status. Init 013 phải chạy sau 011/012.

Apply cả hai DB trước producer mới. Tạo topic conversion.reopened,
fraud.review.resolved.v1, fraud.review.applied.v1 và report.export.requested;
deploy Management consumer/deadline, Report Worker projection/export, Fraud API/Worker
và Notification trước UI. Dashboard/Report Worker cần cùng private storage volume;
Compose/Helm/raw k8s đã có mount. Refresh JWT để nhận permission mới.
Rollback app phải giữ dispute hold và invoice guards; không về app cũ bỏ qua hold,
không sửa invoice Paid/drop command history. CSV expiry mặc định 24 giờ,
lease 2 phút/heartbeat 20 giây, tối đa 3 retry tự động. Dispute deadline cấu hình
qua Disputes:FilingDays/ResponseBusinessDays/Timezone/Holidays.
Chi tiết và bằng chứng tại [F4–F6](../docs/F456_IMPLEMENTATION_RESULTS_2026-11-01.md).

CSV/report Kafka Retry (02/11/2026): Core `0031__report_kafka_retry.sql` / init
`030` bổ sung `run_id` và `delivery_sequence`. Không sửa migration 0029 đã apply.
Tạo topic `report.export.retry` và `report.export.dead-letter`, bên cạnh
`report.export.requested`. Debezium vẫn là publisher duy nhất của Core outbox.

Khi chuyển từ worker cũ, tạm ngưng API xuất/Retry và dừng toàn bộ Report Worker cũ trước migration; migration
enqueue một lần các task Pending/Running cũ, kể cả khi offset đã commit. Sau đó
chạy worker mới, không đăng ký `ReportExportRecoveryWorker`. Không có quét bảng
task định kỳ. Worker giữ record chưa commit khi chờ lease/backoff, pause đúng
partition và tiếp tục poll Kafka. Lỗi retry được lưu cùng outbox trong transaction;
backoff 10/30 giây, tối đa 3 lượt xử lý tính cả lượt đầu, sau đó Failed + DLQ.
Nút Retry tạo run mới và event requested cùng transaction, giữ task ID/asOf.
Message run/sequence cũ không được kích hoạt lại tác vụ mới. Rollback cần dừng
worker mới trước khi đổi; không chạy đồng thời recovery worker cũ và retry worker
mới vì worker cũ không phát retry event. Chi tiết:
[Report Kafka Retry](../docs/REPORT_EXPORT_KAFKA_RETRY_2026-11-02.md).

```powershell
$env:MIGRATOR_CONNECTION_STRING = 'Host=localhost;Port=5433;Database=s2s_core;Username=s2s;Password=s2s_dev_password'
dotnet run --project src/Services/Database/Core.Database.Migrator/Core.Database.Migrator.csproj
```

Docker production dùng `deploy/docker/migration/Dockerfile`; Kubernetes truyền
`MIGRATOR_CONNECTION_STRING` từ `s2s-core-migration` hoặc `s2s-fraud-migration`.

Fraud event-time (08/11/2026): Fraud `0005__event_time_features.sql` include
`database/fraud/014_event_time_features.sql`, bổ sung currency/signature projection
và `fraud_event_feature_inputs` bất biến. Apply migration trước Fraud API/worker
mới, sau đó rollout Core Tracking/Postback phát event schema 2 có click context.
Consumer mới vẫn đọc v1. Redis chỉ cache snapshot đã commit, không trộn velocity
với DB; không cần flush các key velocity cũ để chuyển đổi.

ML schema đổi sang `conv_features_v2`: rebuild dataset/retrain và qua quality gate;
artifact v1 không được loader mới sử dụng. Khi chưa có model v2 phù hợp, chấm bằng
rule fallback. Replay giữ quyết định và output đã lưu, không tự rescore bằng model
mới. Input có retention độc lập raw payload. Không thay checksum migration cũ.
Xem [quy tắc thời gian, phạm vi legacy và rollout](../docs/FRAUD_EVENT_TIME_PIPELINE.md).

Import/export worker (14/11/2026): Core `0032__import_export_workers.sql` include
`database/031_import_export_workers.sql`, đưa các kết quả đối soát CSV cũ vào
`reconciliation.export.requested` cùng task mới trong một transaction. Drain compare
đang chạy trước migration, tạo topic mới rồi rollout API/UI và bốn Core worker.
`Core.Import.Worker` nhận read; `Core.Export.Worker` nhận report export/retry và
reconciliation export. Xem [Import/Export Workers](../docs/IMPORT_EXPORT_WORKERS.md).
