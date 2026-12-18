-- Môi trường thử tích hợp độc lập. Khóa ngoại và trigger không ghi vào clicks, conversions hay outbox.
create table if not exists integration_test_sessions (
    id uuid primary key, campaign_id uuid not null references campaigns(id),
    idempotency_key varchar(100) not null, api_key_hash varchar(64) not null, secret varchar(100) not null,
    expires_at timestamptz not null, expiry_minutes integer not null check(expiry_minutes between 5 and 1440), revoked boolean not null default false,
    commission_type integer not null, commission_value numeric(18,2) not null,
    created_at timestamptz not null default now(), created_by uuid not null references users(id),
    is_deleted boolean not null default false,
    unique(campaign_id,created_by,idempotency_key)
);
create index if not exists ix_integration_sessions_campaign on integration_test_sessions(campaign_id,created_at desc);
create table if not exists sandbox_clicks (
    id uuid primary key,session_id uuid not null references integration_test_sessions(id) on delete cascade,
    click_code varchar(100) not null unique,idempotency_key varchar(100) not null,clicked_at timestamptz not null default now(),
    unique(session_id,idempotency_key),unique(id,session_id)
);
create table if not exists sandbox_orders (
    id uuid primary key,session_id uuid not null references integration_test_sessions(id) on delete cascade,
    click_id uuid not null,order_id varchar(120) not null,payload_hash varchar(64) not null,
    order_amount numeric(18,2) not null check(order_amount>=0),commission_amount numeric(18,2) not null,
    currency varchar(10) not null,created_at timestamptz not null default now(),
    foreign key(click_id,session_id) references sandbox_clicks(id,session_id),unique(session_id,order_id)
);
create table if not exists postback_attempts (
    id uuid primary key,campaign_id uuid not null references campaigns(id),
    session_id uuid references integration_test_sessions(id) on delete cascade,
    environment varchar(12) not null check(environment in ('Production','Sandbox')),
    code varchar(100) not null,accepted boolean not null,correlation_id varchar(100) not null,
    order_reference varchar(64),duration_ms bigint not null check(duration_ms>=0),occurred_at timestamptz not null default now(),
    check((environment='Production' and session_id is null) or (environment='Sandbox' and session_id is not null))
);
create index if not exists ix_postback_attempts_campaign_time on postback_attempts(campaign_id,occurred_at desc);
create index if not exists ix_postback_attempts_session_time on postback_attempts(session_id,occurred_at desc);
create index if not exists ix_postback_attempts_retention on postback_attempts(occurred_at);
