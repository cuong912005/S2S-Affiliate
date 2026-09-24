create table if not exists notifications
(
    id uuid primary key,
    recipient_user_id uuid not null references users(id),
    source_event_id uuid not null,
    idempotency_key varchar(200) not null,
    event_type varchar(100) not null,
    category varchar(50) not null,
    severity varchar(20) not null check (severity in ('info', 'warning', 'critical')),
    title varchar(250) not null,
    body varchar(2000) not null,
    action_url varchar(500),
    data_json jsonb not null default '{}'::jsonb,
    occurred_at timestamp with time zone not null,
    created_at timestamp with time zone not null,
    read_at timestamp with time zone,
    expires_at timestamp with time zone,
    constraint uq_notifications_recipient_idempotency unique (recipient_user_id, idempotency_key)
);

create index if not exists idx_notifications_recipient_created
    on notifications(recipient_user_id, created_at desc, id desc);
create index if not exists idx_notifications_recipient_unread
    on notifications(recipient_user_id, created_at desc)
    where read_at is null;

create table if not exists notification_rules
(
    id uuid primary key,
    user_id uuid not null references users(id),
    scope_type varchar(20) not null check (scope_type in ('category', 'event')),
    scope_key varchar(100) not null,
    in_app_enabled boolean not null default true,
    realtime_enabled boolean not null default true,
    minimum_severity varchar(20) not null default 'info'
        check (minimum_severity in ('info', 'warning', 'critical')),
    conditions_json jsonb not null default '{}'::jsonb,
    created_at timestamp with time zone not null,
    updated_at timestamp with time zone,
    row_version bytea not null default decode(md5(random()::text || clock_timestamp()::text), 'hex'),
    constraint uq_notification_rules_user_scope unique (user_id, scope_type, scope_key)
);

create table if not exists notification_consumer_inbox
(
    event_id uuid primary key,
    topic varchar(200) not null,
    partition integer not null,
    message_offset bigint not null,
    processed_at timestamp with time zone not null
);

create index if not exists idx_notification_consumer_inbox_processed_at
    on notification_consumer_inbox(processed_at);
