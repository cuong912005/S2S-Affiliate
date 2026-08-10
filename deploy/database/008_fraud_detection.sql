create table if not exists fraud_rules
(
    id uuid primary key,
    name varchar(200) not null unique,
    condition_expression varchar(1000) not null,
    action varchar(100) not null,
    risk_score numeric(8, 4) not null,
    status integer not null,
    priority integer not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_fraud_rules_status on fraud_rules(status);
create index if not exists idx_fraud_rules_priority on fraud_rules(priority);

create table if not exists fraud_results
(
    id uuid primary key,
    object_type varchar(50) not null,
    object_id uuid not null,
    campaign_id uuid,
    publisher_id uuid,
    risk_score numeric(8, 4) not null,
    decision integer not null,
    matched_rules_json text,
    reason varchar(1000),
    evaluated_at timestamp with time zone not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_fraud_results_object on fraud_results(object_type, object_id);
create index if not exists idx_fraud_results_decision on fraud_results(decision);
create index if not exists idx_fraud_results_evaluated_at on fraud_results(evaluated_at);

create table if not exists fraud_rule_tests
(
    id uuid primary key,
    rule_id uuid not null references fraud_rules(id),
    sample_data text not null,
    result_json text,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_fraud_rule_tests_rule on fraud_rule_tests(rule_id);
