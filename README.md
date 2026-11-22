# S2S Affiliate Tracking Engine

Đăng nhập Google OAuth/OpenID Connect: [cấu hình và triển khai](docs/GOOGLE_OAUTH.md).

CAPTCHA chống brute force khi đăng nhập: [luồng xác thực và API](docs/LOGIN_CAPTCHA.md).

Tài liệu kiến trúc tổng thể: [Kiến trúc hệ thống](docs/TAI_LIEU_KIEN_TRUC_HE_THONG.md) — thành phần, luồng dữ liệu, Kafka/CDC, Fraud, bảo mật và triển khai; đối chiếu mã nguồn ngày 08/11/2026.

Solution rieng cho he thong S2S Affiliate Tracking Engine bang C#/.NET, tach khoi thu muc bao cao OOAD.

## Muc tieu giai doan 1

- Tao solution va cau truc project rieng.
- Chuan hoa convention dat ten project, namespace va folder.
- Them `.editorconfig`, `Directory.Build.props`, `.gitignore`.
- Them Dockerfile mau cho API va Worker.
- Them `docker-compose` local cho PostgreSQL, Redis, Kafka, MinIO, Elasticsearch, Kibana, APM, Prometheus va Grafana.

## Cau truc chinh

```text
src/
  Core/
    Core.Business/
    Core.DataAccess/
    Core.Dictionary/
    Core.Model/
  Services/
    Api/
      Core.Tracking.Api/
      Core.Postback.Api/
      Core.Management.Api/
      Core.Dashboard.Api/
    Worker/
      Core.Report.Worker/
      Core.Reconciliation.Worker/
      Core.Import.Worker/
      Core.Export.Worker/
    Database/
      Core.Database.Migrator/
    Fraud/
      Fraud.Contracts/
      Fraud.Client/
    FraudPython/
      fraud-api/
      fraud-worker/
    Gateway/
  Shared/
    S2S.SharedKernel/
    S2S.Contracts/
    S2S.Infrastructure/
    S2S.Security/
tests/
deploy/
```

## Lenh co ban

Luồng xử lý file và cách triển khai hai worker riêng: [Import/Export Workers](docs/IMPORT_EXPORT_WORKERS.md).

```powershell
dotnet restore .\S2S.Affiliate.slnx
dotnet build .\S2S.Affiliate.slnx
docker compose -f .\deploy\docker\docker-compose.yml up -d
```

Fraud Detection se duoc phat trien bang Python o giai doan sau; giai doan nay Core chi giu contract/client va folder chuan bi.

API va Worker duoc gom theo boundary deploy (`Services/Api`, `Services/Worker`); Database Migrator nam trong
`Services/Database` de chay nhu migration job doc lap. Redis, Kafka va database duoc dang ky tai composition root
qua `S2S.Infrastructure`; Core chi nhan `IRedisCacheService`, `IEventPublisher`, `IEventHandler<TEvent>`,
`IDbExecutor` va `IUnitOfWorkFactory` qua DI.

## Du lieu demo

Docker Compose tu dong apply seed data sau khi tao schema:

- Core DB: `deploy/database/009_core_seed_demo_data.sql`.
- Fraud DB: `deploy/database/010_fraud_seed_demo_data.sql`.

Tai khoan demo, tat ca dung mat khau `123456`:

| Email | Role | Muc dich |
| --- | --- | --- |
| `admin@example.com` | Admin | Demo toan bo dashboard va thao tac quan tri |
| `advertiser@example.com` | Advertiser | Demo campaign/conversion/bao cao nha quang cao |
| `publisher@example.com` | Publisher | Demo tracking link, hieu qua va hoa don |

Du lieu mau gom campaign active `Summer Sale 2026`, tracking link, click, conversion pending/approved/fraud/paid, doi soat hoan thanh, hoa don da phat hanh, export task, audit log va fraud rules.

Thong tin postback demo cho campaign `cmp_demo_summer`:

```text
campaignCode: cmp_demo_summer
apiKey: ak_demo_summer_2026
secret: sk_demo_summer_2026
```

## Trang thai giai doan 2

- `S2S.SharedKernel` da co base entity, metadata attributes, enum trang thai, result, paging, query filter, permission constants va Kafka topic constants.
- `S2S.Contracts` da co DTO request/response cho auth, user, campaign, tracking, postback, conversion, reconciliation, invoice, report va audit log.
- `S2S.Contracts` da co integration events cho click, conversion, fraud, reconciliation, invoice va report export.
- `Fraud.Contracts` da co contract danh gia gian lan de Core goi Fraud Python sau nay.
- `Fraud.Client` da co interface `IFraudEvaluationClient`.

## Trang thai giai doan 3

- `S2S.Infrastructure` da co `IDbExecutor` dung Dapper/Npgsql, ho tro command, query, script va procedure voi tham so truyen rieng de tranh SQL injection.
- Da co `IUnitOfWorkFactory` de Business Layer tu mo transaction, commit hoac rollback khi xu ly nghiep vu phuc tap.
- Da co Redis cache service, Kafka event publisher, base Kafka consumer worker, middleware correlation id va middleware xu ly loi chung.
- Da co extension `AddS2SInfrastructure(...)` va `UseS2SInfrastructure()` de cac API/Worker dang ky ha tang dung chung.

## Trang thai giai doan 4

- `Core.Model` da co `AuditLogEntity` va danh sach `AuditActions`.
- `Core.DataAccess` da co `IBaseRepository`, `BaseRepository`, `SqlQueryBuilder` va repository audit log.
- `Core.Business` da co `IBaseBusiness`, `BaseBusiness`, `IUserContext`, audit flow tu dong va base REST controller.
- `S2S.Security` da co `[AuthorizeRole]` va `[AuthorizePermission]` de gan role/permission cho controller hoac action.

## Trang thai giai doan 5

- Da co `UserEntity`, `IUserRepository`, `UserRepository` va script `deploy/database/001_auth_user_audit.sql`.
- `S2S.Security` da co PBKDF2 password hasher va JWT token service.
- `Core.Business` da co `IAuthBusiness`, `AuthBusiness`, `IUserBusiness`, `UserBusiness`.
- `Core.Management.Api` da co endpoint auth va user management: login, refresh, me, CRUD user, doi role, khoa/mo khoa.
- Dang nhap sai 5 lan se khoa tam thoi 3 phut; quyen theo role duoc dua vao JWT claim va cache Redis neu Redis duoc cau hinh.

## Trang thai giai doan 6

- Da co `CampaignEntity`, `ICampaignRepository`, `CampaignRepository` va script `deploy/database/002_campaign_commission.sql`.
- `Core.Business` da co `ICampaignBusiness`, `CampaignBusiness` cho CRUD campaign, activate, pause, end va cap nhat hoa hong.
- `Core.Management.Api` da co `CampaignsController` voi endpoint `/api/v1/campaigns`.
- Validate ngay bat dau/ket thuc, landing URL va hoa hong; cap nhat campaign se ghi audit log va xoa cache `campaign:active:{campaignId}`.

## Trang thai giai doan 7

- Da co `TrackingLinkEntity`, `ClickEntity` va script `deploy/database/003_tracking_click.sql`.
- Da co repository tracking link/click va `ITrackingBusiness`, `TrackingBusiness`.
- `Core.Management.Api` da co `/api/v1/tracking-links` de Publisher/Admin tao va tat tracking link.
- `Core.Tracking.Api` da co endpoint public `GET /click/{trackingCode}` de ghi click, sinh `click_id`, publish `click.received` va redirect ve landing URL.
- Tracking link duoc cache theo key `tracking:code:{trackingCode}`; tracking URL doc tu cau hinh `Tracking:BaseUrl`.

## Trang thai giai doan 8

- Da bo sung credential postback cho campaign: `campaignCode`, API key hash va secret HMAC.
- Da co `ConversionEntity`, `IConversionRepository`, `ConversionRepository` va script `deploy/database/004_postback_conversion.sql`.
- `Core.Business` da co `IPostbackBusiness`, `PostbackBusiness` de nhan S2S postback, xac thuc API key/HMAC, chong trung order va tao conversion pending.
- `Core.Postback.Api` da co endpoint `POST /api/v1/postbacks/{campaignCode}`.
- Da co tai lieu cho server nguoi ban hang tai `docs/SELLER_POSTBACK_API.md`.

## Trang thai giai doan 9

- Da bo sung approve/reject/bulk approve cho conversion va audit log cho moi thao tac.
- Da co `ReconciliationEntity`, `ReconciliationItemEntity` va script `deploy/database/005_conversion_approval_reconciliation.sql`.
- `Core.Business` da co `IConversionBusiness`, `ConversionBusiness`, `IReconciliationBusiness`, `ReconciliationBusiness`.
- `Core.Management.Api` da co `/api/v1/conversions` va `/api/v1/reconciliations`.
- Logic danh muc duoc tach sang project `Core.Dictionary`; Advertiser quan ly san pham tai `/api/v1/dictionaries/products` va loai chuyen doi tai `/api/v1/dictionaries/conversion-types`.
- Conversion/postback ho tro them `conversionTypeId`, `productId`, snapshot SKU/ten san pham, so luong va don gia; cac truong mo rong la tuy chon de giu tuong thich client cu.
- Postback ho tro `items` cho don hang nhieu san pham (toi da 100 dong), gom product/SKU/ten/danh muc/so luong/don gia/giam gia/tien te; chu ky mo rong noi cac dong theo dung thu tu payload.
- Bao cao hang hoa tai `/api/v1/reports/advertiser/products`, co bo loc campaign/product/category va cac chi so so luong ban, doanh thu gop, giam gia, doanh thu thuan, gia binh quan.
- Bao cao danh muc tai `/api/v1/reports/advertiser/product-categories` gom SKU, don hang, so luong, doanh thu gop/thuan, giam gia va ty trong doanh thu; breakdown campaign/publisher cung co KPI hang hoa.
- Luong doc bao cao chi truy van `vw_report_clicks`, `vw_report_conversions`, `vw_report_conversion_items`; join va soft-delete duoc dong goi trong migration 015 de repository khong phu thuoc schema table vat ly.
- Luong doc model chinh va danh muc dung `vw_core_campaigns`, `vw_core_conversions`, `vw_core_conversion_items`, `vw_dictionary_products`, `vw_dictionary_conversion_types`; entity khai bao read view rieng, con insert/update/delete van ghi vao bang vat ly (migration 016).
- Doi soat da co luong hoan chinh: upload `.xlsx` rieng tu, validate/preview, compare set-based, ket qua CSV, retry/cancel va profile mapping theo Advertiser. Hai phase read/compare duoc enqueue qua transactional outbox va xu ly boi `Core.Reconciliation.Worker`.
- Tai lieu API va van hanh nam tai `docs/RECONCILIATION_IMPORT_API.md` va `deploy/OPERATIONS.md`.

## Trang thai giai doan 10

- Da co `InvoiceEntity`, `InvoiceLineEntity` va script `deploy/database/006_invoice_payout.sql`.
- `Core.DataAccess` da co repository invoice, invoice line va query conversion approved chua thanh toan.
- `Core.Business` da co `IInvoiceBusiness`, `InvoiceBusiness` de generate, issue, mark-paid, cancel va lay line.
- `Core.Management.Api` da co `/api/v1/invoices`.
- Khi mark-paid, invoice chuyen `Paid` va cac conversion trong invoice chuyen sang `Paid`.

## Trang thai giai doan 11

- Da co `AsyncTaskEntity` va script `deploy/database/007_reporting_async_task.sql`.
- `Core.DataAccess` da co `IReportRepository`, `ReportRepository`, `IAsyncTaskRepository`.
- `Core.Business` da co `IReportBusiness`, `ReportBusiness` de lay metric, breakdown va tao export task.
- `Core.Dashboard.Api` da co `/api/v1/reports` cho Admin, Advertiser, Publisher.
- Bao cao tong hop duoc cache Redis neu co cau hinh; export report tao task va publish `report.export.requested`.

## Trang thai giai doan 12

- Da tao skeleton Python cho Fraud Detection Service trong `src/Services/FraudPython`.
- `fraud-api` co FastAPI endpoint health, evaluate va rules.
- `fraud-worker` doc Kafka `click.received`, `conversion.created` va publish `fraud.evaluated`.
- Da co shared Pydantic models/rule engine va schema `deploy/database/008_fraud_detection.sql`.
- Da them Dockerfile va docker-compose service cho `fraud-api`, `fraud-worker`.
- Tai lieu chi tiet nam o `docs/FRAUD_DETECTION_PYTHON.md`.

## Trang thai giai doan 13

- `docker-compose` da co app services cho 4 Core API, report worker, fraud-api, fraud-worker va init job cho database/Kafka topics.
- Da co Jenkins pipeline tai `deploy/jenkins/Jenkinsfile`.
- Da co Kubernetes manifest mau tai `deploy/k8s`.
- Da co Helm chart tai `deploy/helm/s2s-affiliate`.
- Da co Argo CD application mau tai `deploy/argocd/s2s-affiliate-app.yaml`.
- Tai lieu van hanh nam o `deploy/OPERATIONS.md`.

## Tai lieu frontend va API

- Ke hoach implement frontend nam o `docs/FRONTEND_IMPLEMENTATION_PLAN.md`.
- Tai lieu tong hop tat ca API nam o `docs/API_DOCUMENTATION.md`.

## Trang thai frontend FE-1

- Da tao project React + TypeScript + Vite trong `S2S.Affiliate.UI`.
- Da cai router, TanStack Query, Axios, Ant Design va bo test frontend.
- Da co layout dang nhap mau va dashboard shell rong.
- Da co `.env.example`, Dockerfile va nginx config cho frontend.

## Trang thai frontend FE-2

- Da co `authApi` cho login, refresh token va lay thong tin user hien tai.
- Da co token storage, Axios interceptor gan Bearer token va tu refresh khi gap 401.
- Da co `AuthProvider`, `RequireAuth`, `RequirePermission` va `PermissionGuard`.
- Dashboard route da bat buoc dang nhap; sidebar an/hien theo permission tra ve tu API.
- Trang login da goi Management API that thay cho form mau.

## Trang thai frontend FE-3

- Da co `reportsApi` ket noi Core Dashboard API.
- Dashboard tong quan da nap du lieu theo role Admin, Advertiser, Publisher.
- Da co bo loc khoang ngay, nut tai lai, metric cards, bieu do cot, bieu do tron va bang tong hop.
- Khi Dashboard API chua chay hoac thieu quyen, giao dien hien canh bao thay vi vo trang.

## Trang thai frontend FE-4

- Da co `usersApi` cho search, create, update, change role, lock va unlock user.
- Da co man hinh `Quan ly nguoi dung` cho Admin.
- Ho tro tim kiem, phan trang, tao user, sua ten/trang thai, doi role truc tiep va khoa/mo khoa tai khoan.
- Cac nut thao tac duoc an/hien theo permission `users.create`, `users.update`, `users.change-role`, `users.lock`.

## Trang thai frontend FE-5

- Da co `campaignsApi` cho search, create, update, activate, pause, end, update commission va rotate postback credential.
- Da co man hinh `Quan ly campaign` cho Admin/Advertiser.
- Ho tro tim kiem, phan trang, tao/sua campaign, doi trang thai, cap nhat hoa hong.
- Ho tro rotate credential va copy campaign code, API key, secret de cau hinh postback.
- Cac nut thao tac duoc an/hien theo permission campaign tu backend.

## Trang thai frontend FE-6

- Da co `trackingLinksApi` cho search, create, update va disable tracking link.
- Da co man hinh `Quan ly tracking link` cho Admin/Publisher.
- Ho tro tim kiem, phan trang, tao tracking link tu campaign active, sua source/subId/status.
- Ho tro copy tracking URL va disable tracking link.
- Cac nut thao tac duoc an/hien theo permission `tracking-links.create`, `tracking-links.disable`.

## Trang thai frontend FE-7

- Da co `conversionsApi` cho search, get detail, approve, reject va bulk approve conversion.
- Da co man hinh `Quan ly conversion` cho Admin/Advertiser.
- Ho tro tim kiem, loc theo status/campaign, phan trang va xem chi tiet conversion.
- Ho tro hien fraud score, duyet/tu choi conversion pending va bulk approve cac conversion da chon.
- Cac nut xu ly duyet/tu choi duoc an/hien theo permission `conversions.approve`, `conversions.reject`.
- Conversion Review ho tro `Pending`, `Approved`, `Rejected`, `Fraud`, `Cancelled`, `Refunded`, `PartiallyRefunded` va `Paid`.
- Advertiser co the approve, reject, mark fraud, cancel, refund, dieu chinh hoa hong va gia tri don hang theo state machine.
- Thay doi conversion duoc ghi audit + transactional outbox trong cung transaction; Debezium doc WAL PostgreSQL va route payload sang topic `conversion.*`, khong con worker polling outbox trong Management API.
- Report Worker chi consume Kafka va cap nhat projection idempotent theo `event_id`.

## Trang thai frontend FE-8

- Da co `reconciliationsApi` cho search, create, get items va apply doi soat.
- Da co man hinh `Doi soat` cho Admin/Advertiser.
- Ho tro tim kiem, loc theo status/campaign, phan trang va tao yeu cau doi soat.
- Ho tro xem danh sach dong doi soat va apply ket qua khi task Completed.
- Menu doi soat duoc them vao sidebar va an/hien theo permission `reconciliations.read`.

## Trang thai frontend FE-9

- Da co `invoicesApi` cho search, get lines, generate, issue, mark-paid, cancel va download invoice data.
- Da co man hinh `Hoa don` cho Admin/Publisher.
- Ho tro tim kiem, loc theo status/publisher, phan trang va xem dong hoa don.
- Ho tro tao hoa don theo publisher/ky, phat hanh, ghi nhan thanh toan, huy va tai JSON hoa don.
- Cac nut thao tac duoc an/hien theo permission invoice tu backend.

## Trang thai frontend FE-10

- Da mo rong `reportsApi` cho export report va lay trang thai export task.
- Da co man hinh `Bao cao` theo role Admin/Advertiser/Publisher.
- Ho tro chon loai bao cao, khoang ngay, xem metric/breakdown va tai lai du lieu.
- Ho tro tao task xuat bao cao theo dinh dang xlsx/csv/pdf va polling trang thai task.

## Trang thai frontend FE-11

- Da co `fraudApi` cho health, evaluate va lay danh sach fraud rules.
- Da co man hinh `Fraud Detection` de test danh gia click/conversion va xem rule snapshot.
- Da them menu `Fraud` theo permission `fraud-rules.read`, `fraud-rules.test`.
- Da thay placeholder Audit log bang man hinh tong hop audit summary tu report `admin/audit-summary`.
- Man hinh Audit log ghi ro backend can bo sung API tra cuu log chi tiet de hien bang lich su thao tac.

## Trang thai frontend FE-12

- Da Viet hoa text hien thi trong app sang tieng Viet co dau cho menu, tieu de, nut, modal, bang, toast va thong bao loi.
- Da them `displayLabels` de map role/status/decision tu enum backend sang nhan tieng Viet tren giao dien.
- Cac gia tri enum gui/nhan voi API van giu nguyen de khong pha contract backend.
- Da kiem tra lai lint/build/test frontend.

## Database migrations và GitOps

Kiến trúc CI/CD, PreSync migration Job, thứ tự version và bộ PostgreSQL helper
strict được mô tả tại [deploy/MIGRATIONS.md](deploy/MIGRATIONS.md).
