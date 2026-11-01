-- F5: durable CSV tasks, fenced leases and private output metadata.
alter table async_tasks add column if not exists owner_id uuid;
alter table async_tasks add column if not exists progress_percent integer not null default 0;
alter table async_tasks add column if not exists attempt integer not null default 0;
alter table async_tasks add column if not exists started_at timestamptz;
alter table async_tasks add column if not exists heartbeat_at timestamptz;
alter table async_tasks add column if not exists completed_at timestamptz;
create table if not exists report_exports (
    task_id uuid primary key references async_tasks(id),
    owner_role varchar(20) not null,
    as_of timestamptz not null,
    lease_token uuid,
    lease_until timestamptz,
    next_attempt_at timestamptz not null default now(),
    object_key varchar(500),
    content_type varchar(100),
    size_bytes bigint,
    expires_at timestamptz,
    check (size_bytes is null or size_bytes >= 0)
);
create index if not exists idx_report_exports_recovery on report_exports(next_attempt_at, lease_until);
