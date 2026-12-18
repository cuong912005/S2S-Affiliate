-- Dữ liệu mẫu để khởi tạo cơ sở dữ liệu Fraud của S2S Affiliate.

insert into fraud_rules
(
    id, name, condition_expression, action, risk_score, status, priority,
    created_at, created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '10101010-1010-1010-1010-101010101001',
    'Thieu dia chi IP',
    'missing_ip',
    'MarkSuspicious',
    40.00,
    3,
    10,
    now() - interval '7 days',
    null,
    null,
    null,
    false,
    null
),
(
    '10101010-1010-1010-1010-101010101002',
    'Don hang gia tri cao',
    'amount_gt:3000000',
    'Review',
    70.00,
    3,
    20,
    now() - interval '7 days',
    null,
    null,
    null,
    false,
    null
),
(
    '10101010-1010-1010-1010-101010101003',
    'Thieu user agent',
    'missing_user_agent',
    'Review',
    35.00,
    2,
    30,
    now() - interval '7 days',
    null,
    null,
    null,
    false,
    null
)
on conflict (name) do update
set condition_expression = excluded.condition_expression,
    action = excluded.action,
    risk_score = excluded.risk_score,
    status = excluded.status,
    priority = excluded.priority,
    updated_at = now(),
    is_deleted = false;

insert into fraud_results
(
    id, object_type, object_id, campaign_id, publisher_id, risk_score,
    decision, matched_rules_json, reason, evaluated_at, created_at,
    created_by, updated_at, updated_by, is_deleted, row_version
)
values
(
    '20202020-2020-2020-2020-202020202001',
    'Conversion',
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    12.00,
    1,
    '[]',
    null,
    now() - interval '5 days',
    now() - interval '5 days',
    null,
    null,
    null,
    false,
    null
),
(
    '20202020-2020-2020-2020-202020202002',
    'Conversion',
    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2',
    '44444444-4444-4444-4444-444444444444',
    '33333333-3333-3333-3333-333333333333',
    72.00,
    2,
    '["Don hang gia tri cao"]',
    'Gia tri don hang vuot nguong can kiem tra',
    now() - interval '4 days',
    now() - interval '4 days',
    null,
    null,
    null,
    false,
    null
)
on conflict (id) do update
set risk_score = excluded.risk_score,
    decision = excluded.decision,
    matched_rules_json = excluded.matched_rules_json,
    reason = excluded.reason,
    updated_at = now(),
    is_deleted = false;
