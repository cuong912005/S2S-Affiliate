create table if not exists fraud_review_commands (
    command_id uuid primary key, review_id uuid not null unique references fraud_review_cases(id), actor_id uuid not null,
    idempotency_key varchar(100) not null, request_hash varchar(64) not null, payload_json jsonb not null,
    application_status text not null default 'Pending' check(application_status in ('Pending','Applied','Conflict','ManualAction','Rejected')),
    result_code varchar(100), delivery_status text not null default 'Pending', attempts integer not null default 0,
    lease_until timestamptz, next_attempt_at timestamptz not null default now(), published_at timestamptz,
    created_at timestamptz not null default now(), applied_at timestamptz,
    unique(actor_id,idempotency_key)
);
create index if not exists ix_fraud_review_dispatch on fraud_review_commands(next_attempt_at) where application_status='Pending';
