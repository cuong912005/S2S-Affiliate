alter table fraud_results
    add column if not exists decision_action varchar(30) not null default 'Allow',
    add column if not exists policy_version integer,
    add column if not exists scoring_mode varchar(20),
    add column if not exists ml_probability numeric(10, 8);

create table if not exists fraud_model_versions
(
    id uuid primary key,
    name varchar(150) not null,
    object_type varchar(50) not null,
    version varchar(100) not null,
    dataset_scope varchar(50) not null,
    status varchar(20) not null,
    artifact_uri varchar(1000) not null,
    artifact_sha256 char(64) not null,
    feature_schema_version varchar(100) not null,
    dataset_manifest_sha256 char(64) not null,
    dependency_lock_sha256 char(64) not null,
    code_revision varchar(100),
    trained_from timestamp with time zone,
    trained_to timestamp with time zone,
    label_cutoff timestamp with time zone,
    positive_count integer not null,
    negative_count integer not null,
    metrics_json text not null,
    thresholds_json text not null,
    model_card text not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    approved_at timestamp with time zone,
    approved_by uuid,
    activated_at timestamp with time zone,
    retired_at timestamp with time zone,
    constraint uq_fraud_model_name_version unique(name, version),
    constraint ck_fraud_model_status check (status in ('Candidate', 'Shadow', 'Canary', 'Active', 'Retired', 'Rejected')),
    constraint ck_fraud_model_scope check (dataset_scope in ('poc-external', 'affiliate-domain')),
    constraint ck_fraud_model_counts check (positive_count >= 0 and negative_count >= 0)
);

create unique index if not exists uq_fraud_model_active_object
    on fraud_model_versions(object_type)
    where status = 'Active';
create unique index if not exists uq_fraud_model_shadow_object
    on fraud_model_versions(object_type)
    where status = 'Shadow';
create unique index if not exists uq_fraud_model_canary_object
    on fraud_model_versions(object_type)
    where status = 'Canary';
create index if not exists idx_fraud_model_status_created
    on fraud_model_versions(status, created_at desc);

create table if not exists fraud_decision_policies
(
    id uuid primary key,
    version integer not null unique,
    status varchar(20) not null,
    review_threshold numeric(8, 6) not null,
    block_threshold numeric(8, 6) not null,
    canary_percentage numeric(8, 4) not null default 0,
    auto_action_enabled boolean not null default false,
    kill_switch_enabled boolean not null default true,
    max_auto_actions_per_hour integer not null default 0,
    segment_thresholds_json text,
    created_at timestamp with time zone not null,
    created_by uuid,
    activated_at timestamp with time zone,
    constraint ck_fraud_policy_status check (status in ('Draft', 'Active', 'Retired')),
    constraint ck_fraud_policy_thresholds check (
        review_threshold >= 0 and review_threshold <= 1 and
        block_threshold >= review_threshold and block_threshold <= 1
    ),
    constraint ck_fraud_policy_canary check (canary_percentage >= 0 and canary_percentage <= 100),
    constraint ck_fraud_policy_action_cap check (max_auto_actions_per_hour >= 0)
);

create unique index if not exists uq_fraud_policy_active
    on fraud_decision_policies(status)
    where status = 'Active';

insert into fraud_decision_policies
    (id, version, status, review_threshold, block_threshold, canary_percentage,
     auto_action_enabled, kill_switch_enabled, max_auto_actions_per_hour, created_at, activated_at)
select gen_random_uuid(), 1, 'Active', 0.60, 0.95, 5, false, true, 0, now(), now()
where not exists (select 1 from fraud_decision_policies);

create table if not exists fraud_model_predictions
(
    id uuid primary key,
    evaluation_id uuid not null unique references fraud_results(id) on delete cascade,
    model_version_id uuid not null references fraud_model_versions(id),
    probability numeric(10, 8) not null,
    score numeric(8, 4) not null,
    scoring_mode varchar(20) not null,
    decision_action varchar(30) not null,
    feature_schema_version varchar(100) not null,
    features_json text not null,
    inference_ms numeric(12, 4) not null,
    created_at timestamp with time zone not null,
    constraint ck_fraud_prediction_probability check (probability >= 0 and probability <= 1),
    constraint ck_fraud_prediction_mode check (scoring_mode in ('Shadow', 'Canary', 'Active')),
    constraint ck_fraud_prediction_action check (decision_action in ('Allow', 'Review', 'BlockRecommended'))
);

create index if not exists idx_fraud_predictions_model_time
    on fraud_model_predictions(model_version_id, created_at desc);

create table if not exists fraud_drift_snapshots
(
    id uuid primary key,
    model_version_id uuid not null references fraud_model_versions(id),
    window_from timestamp with time zone not null,
    window_to timestamp with time zone not null,
    sample_count integer not null,
    prediction_psi numeric(12, 8),
    feature_drift_json text not null,
    missing_rate_json text not null,
    severity varchar(20) not null,
    created_at timestamp with time zone not null,
    constraint ck_fraud_drift_severity check (severity in ('Normal', 'Warning', 'Critical'))
);

create index if not exists idx_fraud_drift_model_window
    on fraud_drift_snapshots(model_version_id, window_to desc);

create table if not exists fraud_auto_actions
(
    id uuid primary key,
    evaluation_id uuid not null unique references fraud_results(id),
    policy_version integer not null,
    recommended_action varchar(30) not null,
    execution_status varchar(30) not null,
    reason varchar(500) not null,
    created_at timestamp with time zone not null,
    executed_at timestamp with time zone,
    constraint ck_fraud_auto_action check (recommended_action = 'BlockRecommended'),
    constraint ck_fraud_auto_status check (execution_status in ('Suppressed', 'PendingApproval', 'Executed', 'Failed'))
);

create index if not exists idx_fraud_auto_action_status
    on fraud_auto_actions(execution_status, created_at desc);
