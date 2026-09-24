alter table fraud_rules
    add column if not exists current_version integer not null default 1;

alter table fraud_rules
    alter column condition_expression type varchar(4000);

alter table fraud_results
    add column if not exists rule_score numeric(8, 4),
    add column if not exists model_score numeric(8, 4),
    add column if not exists reason_codes_json text,
    add column if not exists rule_version varchar(100),
    add column if not exists model_version varchar(100),
    add column if not exists feature_schema_version varchar(100),
    add column if not exists correlation_id varchar(200);

create table if not exists fraud_raw_events
(
    event_id uuid primary key,
    source_topic varchar(200) not null,
    source_partition integer not null,
    source_offset bigint not null,
    object_type varchar(50) not null,
    object_id uuid not null,
    campaign_id uuid,
    publisher_id uuid,
    ip_hash char(64),
    device_hash char(64),
    order_hash char(64),
    order_amount numeric(18, 4),
    schema_version integer not null,
    payload_json text not null,
    payload_sha256 char(64) not null,
    occurred_at timestamp with time zone not null,
    received_at timestamp with time zone not null,
    constraint uq_fraud_raw_event_position unique (source_topic, source_partition, source_offset)
);

create index if not exists idx_fraud_raw_events_object
    on fraud_raw_events(object_type, object_id);
create index if not exists idx_fraud_raw_events_ip_time
    on fraud_raw_events(ip_hash, occurred_at) where ip_hash is not null;
create index if not exists idx_fraud_raw_events_device_time
    on fraud_raw_events(device_hash, occurred_at) where device_hash is not null;
create index if not exists idx_fraud_raw_events_publisher_time
    on fraud_raw_events(publisher_id, occurred_at) where publisher_id is not null;
create index if not exists idx_fraud_raw_events_order_time
    on fraud_raw_events(order_hash, occurred_at) where order_hash is not null;

create table if not exists fraud_processed_events
(
    event_id uuid primary key references fraud_raw_events(event_id) on delete cascade,
    status varchar(30) not null,
    attempts integer not null default 1,
    last_error varchar(1000),
    first_seen_at timestamp with time zone not null,
    last_attempt_at timestamp with time zone not null,
    processed_at timestamp with time zone,
    published_at timestamp with time zone,
    constraint ck_fraud_processed_status check (status in ('Pending', 'Processed', 'Published', 'DeadLettered'))
);

create index if not exists idx_fraud_processed_status_attempt
    on fraud_processed_events(status, last_attempt_at);

create table if not exists fraud_feature_snapshots
(
    id uuid primary key,
    evaluation_id uuid not null unique references fraud_results(id) on delete cascade,
    object_type varchar(50) not null,
    object_id uuid not null,
    schema_version varchar(100) not null,
    features_json text not null,
    created_at timestamp with time zone not null
);

create index if not exists idx_fraud_feature_object
    on fraud_feature_snapshots(object_type, object_id, created_at desc);

create table if not exists fraud_rule_versions
(
    id uuid primary key,
    rule_id uuid not null references fraud_rules(id),
    version integer not null,
    name varchar(200) not null,
    condition_expression varchar(4000) not null,
    action varchar(100) not null,
    risk_score numeric(8, 4) not null,
    status integer not null,
    priority integer not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    constraint uq_fraud_rule_version unique (rule_id, version)
);

insert into fraud_rule_versions
(
    id, rule_id, version, name, condition_expression, action,
    risk_score, status, priority, created_at, created_by
)
select gen_random_uuid(), id, current_version, name, condition_expression, action,
       risk_score, status, priority, coalesce(updated_at, created_at), coalesce(updated_by, created_by)
from fraud_rules
where not is_deleted
on conflict (rule_id, version) do nothing;

create table if not exists fraud_review_cases
(
    id uuid primary key,
    evaluation_id uuid not null unique references fraud_results(id),
    object_type varchar(50) not null,
    object_id uuid not null,
    risk_score numeric(8, 4) not null,
    priority varchar(20) not null,
    status varchar(30) not null,
    assignee_id uuid,
    due_at timestamp with time zone not null,
    resolution varchar(30),
    note varchar(2000),
    evidence_json text,
    created_at timestamp with time zone not null,
    updated_at timestamp with time zone,
    resolved_at timestamp with time zone,
    constraint ck_fraud_review_priority check (priority in ('Low', 'Medium', 'High', 'Critical')),
    constraint ck_fraud_review_status check (status in ('Open', 'Assigned', 'Escalated', 'Resolved')),
    constraint ck_fraud_review_resolution check (resolution is null or resolution in ('Valid', 'Fraud', 'Inconclusive'))
);

create index if not exists idx_fraud_review_queue
    on fraud_review_cases(status, priority, due_at, created_at);
create index if not exists idx_fraud_review_object
    on fraud_review_cases(object_type, object_id);

create table if not exists fraud_labels
(
    id uuid primary key,
    object_type varchar(50) not null,
    object_id uuid not null,
    evaluation_id uuid references fraud_results(id),
    label integer not null,
    source varchar(50) not null,
    confidence numeric(5, 4) not null,
    labeled_by uuid,
    labeled_at timestamp with time zone not null,
    constraint ck_fraud_label_value check (label in (0, 1)),
    constraint ck_fraud_label_confidence check (confidence >= 0 and confidence <= 1),
    constraint uq_fraud_label_evaluation_source unique (evaluation_id, source)
);

create index if not exists idx_fraud_labels_object_time
    on fraud_labels(object_type, object_id, labeled_at desc);

create table if not exists fraud_alerts
(
    id uuid primary key,
    evaluation_id uuid not null unique references fraud_results(id),
    severity varchar(20) not null,
    status varchar(30) not null default 'Pending',
    adapter varchar(50) not null default 'InApp',
    payload_json text not null,
    attempts integer not null default 0,
    created_at timestamp with time zone not null,
    delivered_at timestamp with time zone,
    acknowledged_at timestamp with time zone,
    constraint ck_fraud_alert_severity check (severity in ('High', 'Critical')),
    constraint ck_fraud_alert_status check (status in ('Pending', 'Delivered', 'Failed', 'Acknowledged'))
);

create index if not exists idx_fraud_alert_delivery
    on fraud_alerts(status, severity, created_at);

create table if not exists fraud_retention_policies
(
    data_category varchar(50) primary key,
    retention_days integer not null,
    updated_at timestamp with time zone not null,
    constraint ck_fraud_retention_positive check (retention_days > 0)
);

insert into fraud_retention_policies(data_category, retention_days, updated_at)
values
    ('RawEvent', 30, now()),
    ('FeatureSnapshot', 180, now()),
    ('Evaluation', 365, now()),
    ('Audit', 730, now())
on conflict (data_category) do nothing;

create table if not exists fraud_audit_events
(
    id uuid primary key,
    action varchar(100) not null,
    object_type varchar(100) not null,
    object_id uuid not null,
    actor_id uuid,
    before_json text,
    after_json text,
    correlation_id varchar(200),
    created_at timestamp with time zone not null
);

create index if not exists idx_fraud_audit_object
    on fraud_audit_events(object_type, object_id, created_at desc);
