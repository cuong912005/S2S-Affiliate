-- Fail rather than assign an arbitrary currency to a legacy mixed-currency invoice.
do $$
begin
    if exists (
        select il.invoice_id from invoice_lines il
        join conversions c on c.id = il.conversion_id
        where not il.is_deleted
        group by il.invoice_id having count(distinct upper(trim(c.currency))) > 1
    ) then
        raise exception 'Mixed-currency invoice detected; reconcile it before applying invoice currency migration';
    end if;
end $$;

alter table invoices add column if not exists currency varchar(10) not null default 'VND';
alter table invoice_lines add column if not exists currency varchar(10) not null default 'VND';
update invoice_lines il set currency = upper(trim(c.currency)) from conversions c where c.id = il.conversion_id;
update invoices i set currency = x.currency
from (select invoice_id, min(currency) as currency from invoice_lines where not is_deleted group by invoice_id) x
where i.id = x.invoice_id;

alter table invoices add constraint ck_invoices_currency check (currency ~ '^[A-Z]{3,10}$');
alter table invoice_lines add constraint ck_invoice_lines_currency check (currency ~ '^[A-Z]{3,10}$');
drop index if exists idx_invoices_publisher_period;
create unique index idx_invoices_publisher_period on invoices(publisher_id, period_from, period_to, currency)
where is_deleted = false and status <> 4;

-- Cancelled invoices do not reserve a conversion for a later invoice.
update invoice_lines il set is_deleted = true, updated_at = clock_timestamp()
from invoices i where i.id = il.invoice_id and i.status = 4 and not il.is_deleted;
