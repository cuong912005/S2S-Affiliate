create table if not exists invoices
(
    id uuid primary key,
    publisher_id uuid not null references users(id),
    period_from date not null,
    period_to date not null,
    total_amount numeric(18, 2) not null,
    status integer not null,
    issued_at timestamp with time zone,
    paid_at timestamp with time zone,
    payment_reference varchar(200),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_invoices_period check (period_to >= period_from),
    constraint ck_invoices_total_amount_non_negative check (total_amount >= 0)
);

create unique index if not exists idx_invoices_publisher_period
    on invoices(publisher_id, period_from, period_to)
    where is_deleted = false;

create index if not exists idx_invoices_publisher on invoices(publisher_id);
create index if not exists idx_invoices_status on invoices(status);

create table if not exists invoice_lines
(
    id uuid primary key,
    invoice_id uuid not null references invoices(id),
    conversion_id uuid not null references conversions(id),
    order_id varchar(120) not null,
    order_amount numeric(18, 2) not null,
    commission_amount numeric(18, 2) not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create unique index if not exists idx_invoice_lines_conversion
    on invoice_lines(conversion_id)
    where is_deleted = false;

create index if not exists idx_invoice_lines_invoice on invoice_lines(invoice_id);
