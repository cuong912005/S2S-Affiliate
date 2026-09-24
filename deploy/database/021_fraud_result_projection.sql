alter table conversions
    add column if not exists fraud_evaluation_id uuid,
    add column if not exists fraud_evaluated_at timestamp with time zone;

create index if not exists idx_conversions_fraud_evaluated_at
    on conversions(fraud_evaluated_at desc)
    where fraud_evaluated_at is not null;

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
    cv.fraud_evaluation_id,
    cv.fraud_evaluated_at,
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

