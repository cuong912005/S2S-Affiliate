-- Comparison versions are captured when comparing, never inferred from current data.
-- Legacy comparison rows remain visible but must be compared again in a new session
-- before a monetary resolution can be applied.
alter table reconciliation_items add column if not exists system_row_version bytea;

create table if not exists reconciliation_resolutions (
    id uuid primary key,
    reconciliation_id uuid not null references reconciliations(id),
    item_id uuid not null references reconciliation_items(id),
    conversion_id uuid references conversions(id),
    action varchar(40) not null check (action in ('ApproveMatched','AdjustMismatch','Ignore','RequestInvestigation')),
    expected_conversion_version varchar(100),
    idempotency_key varchar(120) not null,
    request_hash char(64) not null,
    status varchar(20) not null check (status in ('Applied','Conflict','Rejected')),
    error_code varchar(100),
    result_json text not null,
    actor_id uuid not null references users(id),
    created_at timestamptz not null default now(),
    constraint uq_reconciliation_resolution_key unique (reconciliation_id,idempotency_key)
);
-- One successful decision for an immutable comparison row, even under a new key.
create unique index if not exists uq_reconciliation_resolution_item_applied
    on reconciliation_resolutions(item_id) where status='Applied';
create index if not exists idx_reconciliation_resolutions_session_created
    on reconciliation_resolutions(reconciliation_id,created_at desc,id);

create or replace function protect_completed_reconciliation_snapshot() returns trigger language plpgsql as $$
begin
    if exists(select 1 from reconciliations r where r.id=old.reconciliation_id and r.stage=9) then
        raise exception 'Completed comparison snapshots are immutable';
    end if;
    return new;
end $$;
drop trigger if exists trg_reconciliation_snapshot_immutable on reconciliation_items;
create trigger trg_reconciliation_snapshot_immutable before update on reconciliation_items
    for each row execute function protect_completed_reconciliation_snapshot();
