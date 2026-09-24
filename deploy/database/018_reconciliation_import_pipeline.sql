-- Reconciliation import/compare pipeline (idempotent)
create table if not exists reconciliation_profiles
(
    id uuid primary key,
    advertiser_id uuid not null references users(id),
    name varchar(200) not null,
    mapping_json jsonb not null default '{}'::jsonb,
    status_mapping_json jsonb not null default '{}'::jsonb,
    timezone varchar(100) not null default 'UTC',
    amount_tolerance numeric(18,2) not null default 0,
    version integer not null default 1,
    is_active boolean not null default true,
    created_at timestamptz not null,
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);
create index if not exists idx_reconciliation_profiles_advertiser on reconciliation_profiles(advertiser_id);

alter table reconciliations add column if not exists advertiser_id uuid references users(id);
alter table reconciliations add column if not exists profile_id uuid references reconciliation_profiles(id);
alter table reconciliations add column if not exists profile_snapshot_json jsonb;
alter table reconciliations add column if not exists stage integer not null default 1;
alter table reconciliations add column if not exists progress_percent integer not null default 0;
alter table reconciliations add column if not exists valid_rows integer not null default 0;
alter table reconciliations add column if not exists invalid_rows integer not null default 0;
alter table reconciliations add column if not exists only_in_system_rows integer not null default 0;
alter table reconciliations add column if not exists only_in_advertiser_rows integer not null default 0;
alter table reconciliations add column if not exists input_file_hash varchar(128);
alter table reconciliations add column if not exists input_object_key varchar(500);
alter table reconciliations add column if not exists input_file_size bigint;
alter table reconciliations add column if not exists result_object_key varchar(500);
alter table reconciliations add column if not exists current_task_id uuid;
alter table reconciliations add column if not exists system_snapshot_at timestamptz;
alter table reconciliations add column if not exists started_at timestamptz;
alter table reconciliations add column if not exists completed_at timestamptz;
alter table reconciliations add column if not exists error_code varchar(100);
create index if not exists idx_reconciliations_advertiser on reconciliations(advertiser_id);

create table if not exists reconciliation_import_rows
(
    id uuid primary key,
    reconciliation_id uuid not null references reconciliations(id),
    row_number integer not null,
    normalized_order_id varchar(120),
    normalized_status varchar(50),
    normalized_amount numeric(18,2),
    normalized_currency varchar(10),
    normalized_converted_at timestamptz,
    validation_status varchar(30) not null,
    error_codes jsonb,
    raw_json jsonb,
    created_at timestamptz not null,
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    unique(reconciliation_id, row_number)
);
create index if not exists idx_reconciliation_import_rows_order on reconciliation_import_rows(reconciliation_id, normalized_order_id);

alter table reconciliation_items add column if not exists conversion_id uuid;
alter table reconciliation_items add column if not exists source_row_number integer;
alter table reconciliation_items add column if not exists outcome integer;
alter table reconciliation_items add column if not exists reason_codes jsonb;
alter table reconciliation_items add column if not exists system_status varchar(50);
alter table reconciliation_items add column if not exists uploaded_status varchar(50);
alter table reconciliation_items add column if not exists system_currency varchar(10);
alter table reconciliation_items add column if not exists uploaded_currency varchar(10);
alter table reconciliation_items add column if not exists system_converted_at timestamptz;
alter table reconciliation_items add column if not exists uploaded_converted_at timestamptz;
alter table reconciliation_items add column if not exists amount_difference numeric(18,2);
create index if not exists idx_reconciliation_items_outcome on reconciliation_items(reconciliation_id, outcome);

alter table async_tasks add column if not exists aggregate_id uuid;
alter table async_tasks add column if not exists owner_id uuid;
alter table async_tasks add column if not exists progress_percent integer not null default 0;
alter table async_tasks add column if not exists attempt integer not null default 0;
alter table async_tasks add column if not exists started_at timestamptz;
alter table async_tasks add column if not exists heartbeat_at timestamptz;
alter table async_tasks add column if not exists completed_at timestamptz;
