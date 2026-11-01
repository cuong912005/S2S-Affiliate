create table if not exists disputes (
    id uuid primary key, campaign_id uuid not null references campaigns(id), publisher_id uuid not null references users(id),
    advertiser_id uuid not null references users(id), conversion_id uuid references conversions(id),
    kind text not null check(kind in ('Conversion','MissingOrder')), order_reference varchar(120), reason varchar(80) not null,
    subject_key text not null, status text not null check(status in ('Open','AwaitingAdvertiser','Escalated','Resolved','Withdrawn')),
    assignee_id uuid references users(id), hold_active boolean not null default false,
    response_due_at timestamptz not null, deadline_timezone text not null default 'Asia/Ho_Chi_Minh',
    resolution text, resolution_application_status text, decision_id uuid unique,
    created_at timestamptz not null default now(), updated_at timestamptz not null default now(),
    row_version bytea not null default decode(md5(random()::text),'hex')
);
create unique index if not exists ux_dispute_active_subject on disputes(publisher_id,subject_key,reason)
    where status in ('Open','AwaitingAdvertiser','Escalated');
create index if not exists ix_disputes_hold on disputes(conversion_id) where hold_active;
create index if not exists ix_disputes_scope on disputes(publisher_id,advertiser_id,created_at desc);
create index if not exists ix_disputes_deadline on disputes(response_due_at) where status in ('Open','AwaitingAdvertiser');
create table if not exists dispute_messages (
    id uuid primary key, dispute_id uuid not null references disputes(id), author_id uuid not null references users(id),
    visibility text not null check(visibility in ('Public','Internal')), body varchar(4000) not null,
    created_at timestamptz not null default now()
);
create table if not exists dispute_attachments (
    id uuid primary key, dispute_id uuid not null references disputes(id), author_id uuid not null references users(id),
    visibility text not null check(visibility in ('Public','Internal')), file_name varchar(180) not null,
    content_type varchar(100) not null, size bigint not null check(size between 1 and 5242880), object_key text not null unique,
    created_at timestamptz not null default now()
);
create table if not exists dispute_transitions (
    id uuid primary key, dispute_id uuid not null references disputes(id), actor_id uuid,
    from_status text, to_status text not null, action text not null, created_at timestamptz not null default now(),
    unique(dispute_id,action,to_status)
);
create table if not exists dispute_commands (
    actor_id uuid not null, idempotency_key varchar(100) not null, request_hash varchar(64) not null,
    result_json jsonb not null, created_at timestamptz not null default now(), primary key(actor_id,idempotency_key)
);
create table if not exists conversion_decision_applications (
    decision_id uuid primary key, conversion_id uuid not null references conversions(id), source text not null,
    created_at timestamptz not null default now()
);
create table if not exists fraud_review_command_inbox (
    command_id uuid primary key, review_id uuid not null, request_hash varchar(64) not null,
    application_status text not null check(application_status in ('Applied','Conflict','ManualAction','Rejected')),
    result_code varchar(100) not null, created_at timestamptz not null default now()
);
