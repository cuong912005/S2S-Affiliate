-- Dữ liệu mẫu để khởi tạo cơ sở dữ liệu Core của S2S Affiliate.
-- Tất cả tài khoản mẫu dùng mật khẩu mặc định 123456.

insert into users
(
    id, email, password_hash, display_name, role, status, failed_login_count,
    locked_until, refresh_token_hash, refresh_token_expires_at, last_login_at,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '11111111-1111-1111-1111-111111111111',
    'admin@example.com',
    'pbkdf2$100000$YWRtaW4tc2VlZC1zYWx0IQ==$KedxeXEKJ3cvWZ0ztpEGhAgHM5e9cFpzu//GfjGSFjw=',
    'Quan tri vien Demo',
    1,
    1,
    0,
    null,
    null,
    null,
    null,
    now() - interval '20 days',
    null,
    null,
    null,
    false,
    null
),
(
    '22222222-2222-2222-2222-222222222222',
    'advertiser@example.com',
    'pbkdf2$100000$YWR2ZXJ0aXNlci1zZWVkLQ==$aPi9GJb383Gfj/WB8FeKqsV38sv5pOrzcmH6EPjY9gY=',
    'Nha quang cao Demo',
    2,
    1,
    0,
    null,
    null,
    null,
    null,
    now() - interval '19 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
),
(
    '33333333-3333-3333-3333-333333333333',
    'publisher@example.com',
    'pbkdf2$100000$cHVibGlzaGVyLXNlZWQtcw==$2jgRp4rtnktsXSFy5sTzt6u+vHyiIPfOJQHx/Mfe0hU=',
    'Publisher Demo',
    3,
    1,
    0,
    null,
    null,
    null,
    null,
    now() - interval '18 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
)
on conflict (email) do update
set display_name = excluded.display_name,
    password_hash = excluded.password_hash,
    role = excluded.role,
    status = excluded.status,
    is_deleted = false;

insert into campaigns
(
    id, advertiser_id, campaign_code, name, landing_url, status, commission_type,
    commission_value, start_date, end_date, postback_api_key_hash, postback_secret,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '44444444-4444-4444-4444-444444444444',
    '22222222-2222-2222-2222-222222222222',
    'cmp_demo_summer',
    'Summer Sale 2026',
    'https://shop.example.com/summer-sale',
    2,
    1,
    10.00,
    current_date - 10,
    current_date + 30,
    '14686e5d4c14663b8c57c568c8afd1482a95cf06889454b3daf7877a427ffe30',
    'sk_demo_summer_2026',
    now() - interval '10 days',
    '11111111-1111-1111-1111-111111111111',
    now() - interval '2 days',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
),
(
    '55555555-5555-5555-5555-555555555555',
    '22222222-2222-2222-2222-222222222222',
    'cmp_demo_fixed',
    'Voucher App Install',
    'https://shop.example.com/app',
    1,
    2,
    25000.00,
    current_date,
    null,
    null,
    null,
    now() - interval '4 days',
    '22222222-2222-2222-2222-222222222222',
    null,
    null,
    false,
    null
)
on conflict (campaign_code) do update
set name = excluded.name,
    landing_url = excluded.landing_url,
    status = excluded.status,
    commission_type = excluded.commission_type,
    commission_value = excluded.commission_value,
    start_date = excluded.start_date,
    end_date = excluded.end_date,
    postback_api_key_hash = excluded.postback_api_key_hash,
    postback_secret = excluded.postback_secret,
    updated_at = now(),
    is_deleted = false;

insert into tracking_links
(
    id, campaign_id, publisher_id, tracking_code, source, sub_id, status,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '66666666-6666-6666-6666-666666666666',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'trk_demo_facebook',
    'facebook',
    'adset-01',
    1,
    now() - interval '9 days',
    '33333333-3333-3333-3333-333333333333',
    null,
    null,
    false,
    null
),
(
    '77777777-7777-7777-7777-777777777777',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'trk_demo_tiktok',
    'tiktok',
    'creator-02',
    1,
    now() - interval '8 days',
    '33333333-3333-3333-3333-333333333333',
    null,
    null,
    false,
    null
),
(
    '88888888-8888-8888-8888-888888888888',
    '55555555-5555-5555-5555-555555555555',
    '33333333-3333-3333-3333-333333333333',
    'trk_demo_disabled',
    'zalo',
    'old-link',
    2,
    now() - interval '6 days',
    '33333333-3333-3333-3333-333333333333',
    null,
    null,
    false,
    null
)
on conflict (tracking_code) do update
set source = excluded.source,
    sub_id = excluded.sub_id,
    status = excluded.status,
    updated_at = now(),
    is_deleted = false;

insert into clicks
(
    id, tracking_link_id, campaign_id, publisher_id, click_code, ip_address,
    user_agent, referrer, fraud_score, status, clicked_at, created_at,
    created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '99999999-9999-9999-9999-999999999991',
    '66666666-6666-6666-6666-666666666666',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'clk_demo_1001',
    '127.0.0.1',
    'Mozilla/5.0 Demo Browser',
    'https://facebook.com/demo',
    12.00,
    5,
    now() - interval '5 days',
    now() - interval '5 days',
    null,
    null,
    null,
    false,
    null
),
(
    '99999999-9999-9999-9999-999999999992',
    '77777777-7777-7777-7777-777777777777',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'clk_demo_1002',
    '10.10.10.20',
    'Mozilla/5.0 Demo Mobile',
    'https://tiktok.com/demo',
    72.00,
    5,
    now() - interval '4 days',
    now() - interval '4 days',
    null,
    null,
    null,
    false,
    null
),
(
    '99999999-9999-9999-9999-999999999993',
    '66666666-6666-6666-6666-666666666666',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'clk_demo_1003',
    '10.10.10.30',
    'Mozilla/5.0 Demo Browser',
    'https://facebook.com/demo',
    8.00,
    3,
    now() - interval '2 days',
    now() - interval '2 days',
    null,
    null,
    null,
    false,
    null
)
on conflict (click_code) do update
set fraud_score = excluded.fraud_score,
    status = excluded.status,
    clicked_at = excluded.clicked_at,
    updated_at = now(),
    is_deleted = false;

insert into conversions
(
    id, click_id, campaign_id, publisher_id, order_id, order_amount, currency,
    commission_amount, fraud_score, status, converted_at, metadata_json,
    approval_note, rejection_reason, reviewed_by, reviewed_at,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1',
    '99999999-9999-9999-9999-999999999991',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'ORDER-DEMO-1001',
    1200000.00,
    'VND',
    120000.00,
    12.00,
    1,
    now() - interval '5 days' + interval '15 minutes',
    '{"customerType":"new","channel":"facebook"}',
    null,
    null,
    null,
    null,
    now() - interval '5 days',
    null,
    null,
    null,
    false,
    null
),
(
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2',
    '99999999-9999-9999-9999-999999999992',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'ORDER-DEMO-1002',
    3500000.00,
    'VND',
    350000.00,
    72.00,
    4,
    now() - interval '4 days' + interval '20 minutes',
    '{"customerType":"returning","channel":"tiktok"}',
    null,
    'Diem gian lan cao',
    '11111111-1111-1111-1111-111111111111',
    now() - interval '3 days',
    now() - interval '4 days',
    null,
    now() - interval '3 days',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
),
(
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa3',
    '99999999-9999-9999-9999-999999999993',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'ORDER-DEMO-1003',
    850000.00,
    'VND',
    85000.00,
    8.00,
    2,
    now() - interval '2 days' + interval '10 minutes',
    '{"customerType":"new","channel":"facebook"}',
    'Don hang hop le',
    null,
    '11111111-1111-1111-1111-111111111111',
    now() - interval '1 days',
    now() - interval '2 days',
    null,
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
),
(
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa4',
    null,
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    'ORDER-DEMO-1004',
    2000000.00,
    'VND',
    200000.00,
    20.00,
    5,
    now() - interval '12 days',
    '{"customerType":"new","channel":"postback"}',
    'Da thanh toan trong hoa don demo',
    null,
    '11111111-1111-1111-1111-111111111111',
    now() - interval '11 days',
    now() - interval '12 days',
    null,
    now() - interval '10 days',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
)
on conflict (campaign_id, order_id) where is_deleted = false do update
set order_amount = excluded.order_amount,
    commission_amount = excluded.commission_amount,
    fraud_score = excluded.fraud_score,
    status = excluded.status,
    metadata_json = excluded.metadata_json,
    approval_note = excluded.approval_note,
    rejection_reason = excluded.rejection_reason,
    reviewed_by = excluded.reviewed_by,
    reviewed_at = excluded.reviewed_at,
    updated_at = now(),
    is_deleted = false;

insert into reconciliations
(
    id, campaign_id, from_date, to_date, file_name, object_storage_key,
    status, total_rows, matched_rows, mismatched_rows, error_message,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    '44444444-4444-4444-4444-444444444444',
    current_date - 14,
    current_date,
    'demo-reconciliation.csv',
    'reconciliations/demo-reconciliation.csv',
    3,
    3,
    2,
    1,
    null,
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    now() - interval '1 hours',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
)
on conflict (id) do update
set status = excluded.status,
    total_rows = excluded.total_rows,
    matched_rows = excluded.matched_rows,
    mismatched_rows = excluded.mismatched_rows,
    updated_at = now(),
    is_deleted = false;

insert into reconciliation_items
(
    id, reconciliation_id, order_id, match_status, reason, system_amount,
    uploaded_amount, created_at, created_by, updated_at, updated_by,
    is_deleted, row_version
)
values
(
    'cccccccc-cccc-cccc-cccc-ccccccccccc1',
    'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    'ORDER-DEMO-1001',
    'Matched',
    null,
    1200000.00,
    1200000.00,
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
),
(
    'cccccccc-cccc-cccc-cccc-ccccccccccc2',
    'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    'ORDER-DEMO-1003',
    'Matched',
    null,
    850000.00,
    850000.00,
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
),
(
    'cccccccc-cccc-cccc-cccc-ccccccccccc3',
    'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    'ORDER-DEMO-1002',
    'Mismatched',
    'Advertiser bao gia tri khac he thong',
    3500000.00,
    3400000.00,
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
)
on conflict (id) do update
set match_status = excluded.match_status,
    reason = excluded.reason,
    system_amount = excluded.system_amount,
    uploaded_amount = excluded.uploaded_amount,
    updated_at = now(),
    is_deleted = false;

insert into invoices
(
    id, publisher_id, period_from, period_to, currency, total_amount, status,
    issued_at, paid_at, payment_reference, created_at, created_by,
    updated_at, updated_by, is_deleted, row_version
)
values
(
    'dddddddd-dddd-dddd-dddd-dddddddddddd',
    '33333333-3333-3333-3333-333333333333',
    current_date - 30,
    current_date,
    'VND',
    200000.00,
    2,
    now() - interval '6 hours',
    null,
    null,
    now() - interval '6 hours',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
)
on conflict (id) do update
set period_from = excluded.period_from,
    period_to = excluded.period_to,
    currency = excluded.currency,
    total_amount = excluded.total_amount,
    status = excluded.status,
    issued_at = excluded.issued_at,
    paid_at = excluded.paid_at,
    payment_reference = excluded.payment_reference,
    updated_at = now(),
    is_deleted = false;

insert into invoice_lines
(
    id, invoice_id, conversion_id, order_id, order_amount, commission_amount, currency,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
    'dddddddd-dddd-dddd-dddd-dddddddddddd',
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa4',
    'ORDER-DEMO-1004',
    2000000.00,
    200000.00,
    'VND',
    now() - interval '6 hours',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
)
on conflict (conversion_id) where is_deleted = false do update
set order_amount = excluded.order_amount,
    commission_amount = excluded.commission_amount,
    currency = excluded.currency,
    updated_at = now(),
    is_deleted = false;

insert into async_tasks
(
    id, task_type, status, payload_json, result_url, error_message,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    'ffffffff-ffff-ffff-ffff-fffffffffff1',
    'report-export',
    3,
    '{"reportType":"admin:overview","format":"xlsx"}',
    'https://minio.example.local/reports/demo-admin-overview.xlsx',
    null,
    now() - interval '3 hours',
    '11111111-1111-1111-1111-111111111111',
    now() - interval '2 hours',
    '11111111-1111-1111-1111-111111111111',
    false,
    null
)
on conflict (id) do update
set status = excluded.status,
    payload_json = excluded.payload_json,
    result_url = excluded.result_url,
    updated_at = now(),
    is_deleted = false;

insert into audit_logs
(
    id, actor_id, actor_role, action, object_type, object_id,
    before_json, after_json, ip_address, user_agent, correlation_id,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    'abababab-abab-abab-abab-ababababab01',
    '11111111-1111-1111-1111-111111111111',
    'Admin',
    'Create',
    'Campaign',
    '44444444-4444-4444-4444-444444444444',
    null,
    '{"name":"Summer Sale 2026","status":"Active"}',
    '127.0.0.1',
    'Demo browser',
    'seed-demo',
    now() - interval '10 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
),
(
    'abababab-abab-abab-abab-ababababab02',
    '11111111-1111-1111-1111-111111111111',
    'Admin',
    'Approve',
    'Conversion',
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa3',
    '{"status":"Pending"}',
    '{"status":"Approved"}',
    '127.0.0.1',
    'Demo browser',
    'seed-demo',
    now() - interval '1 days',
    '11111111-1111-1111-1111-111111111111',
    null,
    null,
    false,
    null
)
on conflict (id) do update
set after_json = excluded.after_json,
    updated_at = now(),
    is_deleted = false;
