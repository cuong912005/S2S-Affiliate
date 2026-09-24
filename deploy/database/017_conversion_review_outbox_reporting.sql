alter table conversions
    add column if not exists refunded_amount numeric(18, 2) not null default 0;

alter table conversions
    add column if not exists last_change_reason varchar(500);

alter table conversions drop constraint if exists ck_conversions_refunded_amount_non_negative;
alter table conversions add constraint ck_conversions_refunded_amount_non_negative check (refunded_amount >= 0);

create table if not exists outbox_messages
(
    id uuid primary key,
    topic varchar(200) not null,
    message_key varchar(200) not null,
    payload_json text not null,
    occurred_at timestamp with time zone not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

drop index if exists idx_outbox_messages_pending;

create index if not exists idx_outbox_messages_occurred_at
    on outbox_messages(occurred_at, id);

create table if not exists processed_integration_events
(
    event_id uuid primary key,
    event_type varchar(200) not null,
    occurred_at timestamp with time zone not null,
    processed_at timestamp with time zone not null
);

create table if not exists report_conversion_facts
(
    conversion_id uuid primary key references conversions(id),
    campaign_id uuid not null,
    publisher_id uuid,
    order_id varchar(120) not null,
    order_amount numeric(18, 2) not null,
    commission_amount numeric(18, 2) not null,
    refunded_amount numeric(18, 2) not null,
    currency varchar(10) not null,
    conversion_status integer not null,
    last_change_type varchar(100) not null,
    last_change_reason varchar(500),
    last_event_id uuid not null,
    last_event_at timestamp with time zone not null,
    updated_at timestamp with time zone not null
);

create index if not exists idx_report_conversion_facts_campaign on report_conversion_facts(campaign_id);
create index if not exists idx_report_conversion_facts_publisher on report_conversion_facts(publisher_id);
create index if not exists idx_report_conversion_facts_status on report_conversion_facts(conversion_status);

create or replace view vw_core_conversions as
select
    cv.id,
    cv.conversion_type_id,
    cv.product_id,
    cv.click_id,
    cv.campaign_id,
    cv.publisher_id,
    cv.order_id,
    cv.product_sku,
    cv.product_name,
    cv.quantity,
    cv.unit_price,
    cv.order_amount,
    cv.currency,
    cv.commission_amount,
    cv.fraud_score,
    cv.status,
    cv.converted_at,
    cv.metadata_json,
    cv.approval_note,
    cv.rejection_reason,
    cv.reviewed_by,
    cv.reviewed_at,
    cv.created_at,
    cv.created_by,
    cv.updated_at,
    cv.updated_by,
    cv.is_deleted,
    cv.row_version,
    exists (
        select 1
        from invoice_lines il
        where il.conversion_id = cv.id
          and il.is_deleted = false
    ) as is_invoiced,
    cv.refunded_amount,
    cv.last_change_reason
from conversions cv
where cv.is_deleted = false;

create or replace view vw_report_conversions as
select
    cv.id as conversion_id,
    cv.click_id,
    cv.campaign_id,
    cp.advertiser_id,
    cv.publisher_id,
    cv.conversion_type_id,
    cv.order_id,
    coalesce(rcf.order_amount, cv.order_amount) as order_amount,
    cv.currency,
    coalesce(rcf.commission_amount, cv.commission_amount) as commission_amount,
    cv.fraud_score,
    coalesce(rcf.conversion_status, cv.status) as conversion_status,
    cv.converted_at,
    cv.reviewed_at,
    coalesce(rcf.refunded_amount, cv.refunded_amount) as refunded_amount
from conversions cv
join campaigns cp on cp.id = cv.campaign_id
left join report_conversion_facts rcf on rcf.conversion_id = cv.id
where cv.is_deleted = false
  and cp.is_deleted = false;

create or replace view vw_report_conversion_items as
select
    ci.id as conversion_item_id,
    ci.conversion_id,
    cv.click_id,
    cv.campaign_id,
    cp.advertiser_id,
    cv.publisher_id,
    cv.conversion_type_id,
    cv.order_id,
    coalesce(rcf.order_amount, cv.order_amount) as order_amount,
    coalesce(rcf.commission_amount, cv.commission_amount) as commission_amount,
    cv.fraud_score,
    coalesce(rcf.conversion_status, cv.status) as conversion_status,
    cv.converted_at,
    ci.product_id,
    coalesce(ci.product_id::text, ci.sku) as product_key,
    ci.sku,
    ci.product_name,
    ci.category,
    ci.quantity,
    ci.unit_price,
    ci.discount_amount,
    ci.line_amount,
    ci.currency
from conversion_items ci
join conversions cv on cv.id = ci.conversion_id
join campaigns cp on cp.id = cv.campaign_id
left join report_conversion_facts rcf on rcf.conversion_id = cv.id
where ci.is_deleted = false
  and cv.is_deleted = false
  and cp.is_deleted = false;
