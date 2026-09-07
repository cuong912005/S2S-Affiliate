create or replace view vw_dictionary_products as
select
    p.id,
    p.advertiser_id,
    p.sku,
    p.name,
    p.description,
    p.category,
    p.unit_price,
    p.currency,
    p.image_url,
    p.product_url,
    p.is_active,
    p.created_at,
    p.created_by,
    p.updated_at,
    p.updated_by,
    p.is_deleted,
    p.row_version
from products p
where p.is_deleted = false;

create or replace view vw_dictionary_conversion_types as
select
    ct.id,
    ct.advertiser_id,
    ct.code,
    ct.name,
    ct.description,
    ct.category,
    ct.attribution_window_days,
    ct.default_value,
    ct.currency,
    ct.is_active,
    ct.created_at,
    ct.created_by,
    ct.updated_at,
    ct.updated_by,
    ct.is_deleted,
    ct.row_version
from conversion_types ct
where ct.is_deleted = false;

create or replace view vw_core_campaigns as
select
    c.id,
    c.advertiser_id,
    c.campaign_code,
    c.name,
    c.landing_url,
    c.status,
    c.commission_type,
    c.commission_value,
    c.start_date,
    c.end_date,
    c.postback_api_key_hash,
    c.postback_secret,
    c.created_at,
    c.created_by,
    c.updated_at,
    c.updated_by,
    c.is_deleted,
    c.row_version
from campaigns c
where c.is_deleted = false;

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
    ) as is_invoiced
from conversions cv
where cv.is_deleted = false;

create or replace view vw_core_conversion_items as
select
    ci.id,
    ci.conversion_id,
    ci.product_id,
    ci.sku,
    ci.product_name,
    ci.category,
    ci.quantity,
    ci.unit_price,
    ci.discount_amount,
    ci.line_amount,
    ci.currency,
    ci.created_at,
    ci.created_by,
    ci.updated_at,
    ci.updated_by,
    ci.is_deleted,
    ci.row_version
from conversion_items ci
where ci.is_deleted = false;

comment on view vw_dictionary_products is 'Stable read contract for advertiser product catalogs.';
comment on view vw_dictionary_conversion_types is 'Stable read contract for advertiser conversion-type catalogs.';
comment on view vw_core_campaigns is 'Stable read contract for campaigns.';
comment on view vw_core_conversions is 'Stable read contract for conversions, including invoice membership.';
comment on view vw_core_conversion_items is 'Stable read contract for conversion merchandise lines.';
