-- Nullable additions preserve unknown legacy input; no inferred history/backfill.
alter table clicks
    add column if not exists source varchar(200),
    add column if not exists sub_id varchar(200),
    add column if not exists source_snapshot_captured boolean not null default false;

alter table conversions
    add column if not exists postback_payload_hash varchar(64);

-- Fail on drift instead of accepting incompatible pre-existing columns.
do $$
declare item record;
begin
    for item in select * from (values
        ('clicks', 'source', 'character varying(200)', false),
        ('clicks', 'sub_id', 'character varying(200)', false),
        ('clicks', 'source_snapshot_captured', 'boolean', true),
        ('conversions', 'postback_payload_hash', 'character varying(64)', false)
    ) as expected(table_name, column_name, type_name, not_null)
    loop
        if not exists (
            select 1 from pg_attribute a
            join pg_class c on c.oid = a.attrelid
            join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = current_schema() and c.relname = item.table_name
              and a.attname = item.column_name and not a.attisdropped
              and format_type(a.atttypid, a.atttypmod) = item.type_name
              and a.attnotnull = item.not_null
        ) then
            raise exception 'F0 schema contract mismatch: %.%', item.table_name, item.column_name;
        end if;
    end loop;
end $$;

create or replace view vw_core_conversions as
select
    cv.id, cv.conversion_type_id, cv.product_id, cv.click_id, cv.campaign_id,
    cv.publisher_id, cv.order_id, cv.product_sku, cv.product_name, cv.quantity,
    cv.unit_price, cv.order_amount, cv.currency, cv.commission_amount, cv.fraud_score,
    cv.fraud_evaluation_id, cv.fraud_evaluated_at, cv.status, cv.converted_at,
    cv.metadata_json, cv.approval_note, cv.rejection_reason, cv.reviewed_by,
    cv.reviewed_at, cv.created_at, cv.created_by, cv.updated_at, cv.updated_by,
    cv.is_deleted, cv.row_version,
    exists (select 1 from invoice_lines il where il.conversion_id = cv.id and not il.is_deleted) as is_invoiced,
    cv.refunded_amount, cv.last_change_reason,
    cv.postback_payload_hash
from conversions cv
where not cv.is_deleted;

create or replace view vw_report_clicks as
select c.id as click_id, c.campaign_id, cp.advertiser_id, c.publisher_id,
    c.status as click_status, c.fraud_score, c.clicked_at,
    c.source, c.sub_id, c.source_snapshot_captured
from clicks c
join campaigns cp on cp.id = c.campaign_id
where not c.is_deleted and not cp.is_deleted;

comment on column conversions.postback_payload_hash is 'Immutable v1 input fingerprint; NULL means the legacy original request is unknown.';
comment on column clicks.source_snapshot_captured is 'False for legacy clicks; true for new snapshots even when source/sub_id are NULL.';
