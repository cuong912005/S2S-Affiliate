-- Public history contains fixed reason codes and amounts only. Never backfill internal notes.
create table if not exists conversion_public_history
(
    id bigserial primary key,
    conversion_id uuid not null references conversions(id),
    occurred_at timestamp with time zone not null,
    status integer not null,
    order_amount numeric(18,2) not null,
    commission_amount numeric(18,2) not null,
    currency varchar(10) not null,
    public_reason_code varchar(50) not null,
    invoice_id uuid references invoices(id),
    is_legacy_snapshot boolean not null default false
);
create index if not exists idx_public_history_conversion on conversion_public_history(conversion_id, id);
create unique index if not exists idx_public_history_legacy on conversion_public_history(conversion_id) where is_legacy_snapshot;
create index if not exists idx_conversions_publisher_date_id on conversions(publisher_id, converted_at desc, id desc) where not is_deleted;
create index if not exists idx_audit_actor_date_id on audit_logs(actor_id, created_at desc, id desc) where not is_deleted;
create index if not exists idx_audit_object_date_id on audit_logs(object_type, object_id, created_at desc, id desc) where not is_deleted;
create index if not exists idx_audit_action_date_id on audit_logs(action, created_at desc, id desc) where not is_deleted;
create index if not exists idx_audit_correlation on audit_logs(correlation_id) where not is_deleted;

insert into conversion_public_history(conversion_id, occurred_at, status, order_amount, commission_amount, currency, public_reason_code, is_legacy_snapshot)
select c.id, coalesce(c.updated_at, c.created_at), c.status, c.order_amount, c.commission_amount, c.currency, 'legacy-snapshot', true
from conversions c where not c.is_deleted
    and not exists (select 1 from conversion_public_history h where h.conversion_id = c.id)
on conflict do nothing;

create or replace function append_conversion_public_history() returns trigger language plpgsql as $$
declare reason varchar(50);
begin
    if new.is_deleted then return new; end if;
    if tg_op = 'UPDATE' then
        if new.status is not distinct from old.status and new.order_amount is not distinct from old.order_amount
            and new.commission_amount is not distinct from old.commission_amount then return new; end if;
    end if;
    reason := case new.status when 1 then 'pending' when 2 then 'approved' when 3 then 'rejected'
        when 4 then 'fraud' when 5 then 'paid' when 6 then 'cancelled' when 7 then 'refunded'
        when 8 then 'partially-refunded' else 'status-updated' end;
    if tg_op = 'UPDATE' and new.status = old.status then reason := 'amount-adjusted'; end if;
    insert into conversion_public_history(conversion_id, occurred_at, status, order_amount, commission_amount, currency, public_reason_code)
    values(new.id, clock_timestamp(), new.status, new.order_amount, new.commission_amount, new.currency, reason);
    return new;
end $$;
drop trigger if exists trg_conversion_public_history on conversions;
create trigger trg_conversion_public_history after insert or update on conversions
    for each row execute function append_conversion_public_history();

create or replace function append_invoice_line_public_history() returns trigger language plpgsql as $$
declare reason varchar(50);
begin
    if tg_op = 'INSERT' then
        if new.is_deleted then return new; end if;
        reason := 'invoice-reserved';
    else
        if new.is_deleted = old.is_deleted then return new; end if;
        reason := case when new.is_deleted then 'invoice-released' else 'invoice-reserved' end;
    end if;
    insert into conversion_public_history(conversion_id, occurred_at, status, order_amount, commission_amount, currency, public_reason_code, invoice_id)
    select c.id, clock_timestamp(), c.status, c.order_amount, c.commission_amount, c.currency, reason, new.invoice_id
    from conversions c join invoices i on i.id = new.invoice_id and i.publisher_id = c.publisher_id
    where c.id = new.conversion_id and not c.is_deleted;
    return new;
end $$;
drop trigger if exists trg_invoice_line_public_history on invoice_lines;
create trigger trg_invoice_line_public_history after insert or update on invoice_lines
    for each row execute function append_invoice_line_public_history();

create or replace function append_invoice_status_public_history() returns trigger language plpgsql as $$
begin
    if new.status = old.status or new.is_deleted then return new; end if;
    insert into conversion_public_history(conversion_id, occurred_at, status, order_amount, commission_amount, currency, public_reason_code, invoice_id)
    select c.id, clock_timestamp(), c.status, c.order_amount, c.commission_amount, c.currency,
        case new.status when 2 then 'invoice-issued' when 3 then 'invoice-paid' when 4 then 'invoice-cancelled' else 'invoice-updated' end, new.id
    from invoice_lines il join conversions c on c.id = il.conversion_id and c.publisher_id = new.publisher_id
    where il.invoice_id = new.id and not il.is_deleted and not c.is_deleted;
    return new;
end $$;
drop trigger if exists trg_invoice_status_public_history on invoices;
create trigger trg_invoice_status_public_history after update on invoices
    for each row execute function append_invoice_status_public_history();

create or replace function deny_public_history_changes() returns trigger language plpgsql as $$
begin
    raise exception 'Public conversion history is append-only';
end $$;
drop trigger if exists trg_public_history_immutable on conversion_public_history;
create trigger trg_public_history_immutable before update or delete on conversion_public_history
    for each row execute function deny_public_history_changes();

create or replace view vw_publisher_conversions as
select c.id, c.publisher_id, c.campaign_id, coalesce(ca.name, '') as campaign_name, c.order_id,
    c.converted_at, c.order_amount, c.commission_amount, c.refunded_amount, c.currency, c.status,
    case when c.status = 5 or i.status = 3 then 'Paid' when i.id is not null then 'Invoiced'
        when c.status = 1 then 'Pending' when c.status in (2,8) then 'Approved'
        when c.status = 3 then 'Rejected' when c.status = 4 then 'Fraud' when c.status = 6 then 'Cancelled'
        when c.status = 7 then 'Refunded' else 'Other' end as earnings_stage,
    case c.status when 1 then 'pending' when 2 then 'approved' when 3 then 'rejected' when 4 then 'fraud'
        when 5 then 'paid' when 6 then 'cancelled' when 7 then 'refunded' when 8 then 'partially-refunded'
        else 'status-updated' end as public_reason_code,
    i.id as invoice_id, i.status as invoice_status,
    (exists(select 1 from conversion_public_history h where h.conversion_id = c.id and h.is_legacy_snapshot)
        or not exists(select 1 from conversion_public_history h where h.conversion_id = c.id)) as history_is_partial,
    c.created_at, c.created_by, c.updated_at, c.updated_by, c.is_deleted, c.row_version
from conversions c left join campaigns ca on ca.id = c.campaign_id
left join lateral (
    select inv.id, inv.status from invoice_lines il join invoices inv on inv.id = il.invoice_id
    where il.conversion_id = c.id and not il.is_deleted and not inv.is_deleted and inv.status <> 4
        and inv.publisher_id = c.publisher_id and inv.currency = c.currency and il.currency = c.currency
    order by inv.created_at desc, inv.id desc limit 1
) i on true;
