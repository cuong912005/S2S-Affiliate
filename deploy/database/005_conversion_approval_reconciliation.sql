alter table conversions
    add column if not exists approval_note varchar(500);

alter table conversions
    add column if not exists rejection_reason varchar(500);

alter table conversions
    add column if not exists reviewed_by uuid;

alter table conversions
    add column if not exists reviewed_at timestamp with time zone;

create table if not exists reconciliations
(
    id uuid primary key,
    campaign_id uuid not null references campaigns(id),
    from_date date not null,
    to_date date not null,
    file_name varchar(300) not null,
    object_storage_key varchar(500) not null,
    status integer not null,
    total_rows integer not null default 0,
    matched_rows integer not null default 0,
    mismatched_rows integer not null default 0,
    error_message varchar(1000),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_reconciliations_date_range check (to_date >= from_date)
);

create index if not exists idx_reconciliations_campaign on reconciliations(campaign_id);
create index if not exists idx_reconciliations_status on reconciliations(status);
create index if not exists idx_reconciliations_created_at on reconciliations(created_at);

create table if not exists reconciliation_items
(
    id uuid primary key,
    reconciliation_id uuid not null references reconciliations(id),
    order_id varchar(120) not null,
    match_status varchar(50) not null,
    reason varchar(500),
    system_amount numeric(18, 2),
    uploaded_amount numeric(18, 2),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_reconciliation_items_reconciliation on reconciliation_items(reconciliation_id);
create index if not exists idx_reconciliation_items_order_id on reconciliation_items(order_id);
