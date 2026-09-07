create table if not exists users
(
    id uuid primary key,
    email varchar(320) not null unique,
    password_hash varchar(500) not null,
    display_name varchar(200),
    role integer not null,
    status integer not null,
    failed_login_count integer not null default 0,
    locked_until timestamp with time zone,
    refresh_token_hash varchar(500),
    refresh_token_expires_at timestamp with time zone,
    last_login_at timestamp with time zone,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);  

create index if not exists idx_users_status on users(status);
create index if not exists idx_users_role on users(role);
create index if not exists idx_users_refresh_token_hash on users(refresh_token_hash);

create table if not exists audit_logs
(
    id uuid primary key,
    actor_id uuid,
    actor_role varchar(50) not null,
    action varchar(100) not null,
    object_type varchar(100) not null,
    object_id varchar(100) not null,
    before_json text,
    after_json text,
    ip_address varchar(100),
    user_agent varchar(500),
    correlation_id varchar(100),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_audit_logs_actor on audit_logs(actor_id);
create index if not exists idx_audit_logs_object on audit_logs(object_type, object_id);
create index if not exists idx_audit_logs_created_at on audit_logs(created_at);
