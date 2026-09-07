create or replace view vw_report_clicks as
select
    c.id as click_id,
    c.campaign_id,
    cp.advertiser_id,
    c.publisher_id,
    c.status as click_status,
    c.fraud_score,
    c.clicked_at
from clicks c
join campaigns cp on cp.id = c.campaign_id
where c.is_deleted = false
  and cp.is_deleted = false;

create or replace view vw_report_conversions as
select
    cv.id as conversion_id,
    cv.click_id,
    cv.campaign_id,
    cp.advertiser_id,
    cv.publisher_id,
    cv.conversion_type_id,
    cv.order_id,
    cv.order_amount,
    cv.currency,
    cv.commission_amount,
    cv.fraud_score,
    cv.status as conversion_status,
    cv.converted_at,
    cv.reviewed_at
from conversions cv
join campaigns cp on cp.id = cv.campaign_id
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
    cv.order_amount,
    cv.commission_amount,
    cv.fraud_score,
    cv.status as conversion_status,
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
where ci.is_deleted = false
  and cv.is_deleted = false
  and cp.is_deleted = false;

comment on view vw_report_clicks is 'Stable read contract for click reporting.';
comment on view vw_report_conversions is 'Stable read contract for conversion reporting.';
comment on view vw_report_conversion_items is 'Stable read contract for merchandise reporting at conversion-item grain.';
