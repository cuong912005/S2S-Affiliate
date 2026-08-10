create table if not exists async_tasks
(
    id uuid primary key,
    task_type varchar(100) not null,
    status integer not null,
    payload_json text,
    result_url varchar(500),
    error_message varchar(1000),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_async_tasks_type on async_tasks(task_type);
create index if not exists idx_async_tasks_status on async_tasks(status);
create index if not exists idx_async_tasks_created_at on async_tasks(created_at);
