-- Complete the reconciliation import pipeline metadata and safety constraints.
alter table reconciliation_profiles add column if not exists culture varchar(50) not null default 'en-US';
alter table reconciliation_profiles add column if not exists header_row integer not null default 1;
alter table reconciliation_profiles add column if not exists sheet_name varchar(100);
alter table reconciliations alter column profile_snapshot_json type text using profile_snapshot_json::text;

alter table reconciliation_profiles drop constraint if exists ck_reconciliation_profiles_header_row;
alter table reconciliation_profiles add constraint ck_reconciliation_profiles_header_row check (header_row > 0);
alter table reconciliations drop constraint if exists ck_reconciliations_progress;
alter table reconciliations add constraint ck_reconciliations_progress check (progress_percent between 0 and 100);

create index if not exists idx_reconciliation_items_reconciliation_order
    on reconciliation_items(reconciliation_id, order_id);
create index if not exists idx_async_tasks_aggregate
    on async_tasks(aggregate_id, created_at desc);
