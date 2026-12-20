-- Reporting read model. Source writes record durable invalidations in the same transaction.
create table report_campaigns (
    campaign_id uuid primary key,
    advertiser_id uuid not null,
    campaign_code varchar(80) not null,
    campaign_name varchar(200) not null
);
create index idx_report_campaigns_advertiser on report_campaigns(advertiser_id);

create table report_partners (
    partner_id uuid primary key,
    partner_name varchar(320) not null
);

create table report_orders (
    conversion_id uuid primary key,
    click_id uuid,
    campaign_id uuid not null,
    publisher_id uuid,
    conversion_type_id uuid,
    order_id varchar(120) not null,
    order_amount numeric(18,2) not null,
    commission_amount numeric(18,2) not null,
    refunded_amount numeric(18,2) not null,
    currency varchar(10) not null,
    fraud_score numeric(8,4) not null,
    conversion_status integer not null,
    converted_at timestamptz not null,
    reviewed_at timestamptz,
    created_at timestamptz not null,
    projected_at timestamptz not null
);
create index idx_report_orders_period on report_orders(converted_at, conversion_id);
create index idx_report_orders_campaign_period on report_orders(campaign_id, converted_at);
create index idx_report_orders_publisher_period on report_orders(publisher_id, converted_at);

create table report_order_items (
    conversion_id uuid not null references report_orders(conversion_id) on delete cascade,
    line_id uuid not null,
    is_placeholder boolean not null,
    product_id uuid,
    sku varchar(100),
    product_name varchar(250),
    category varchar(150),
    quantity integer not null,
    unit_price numeric(18,2),
    discount_amount numeric(18,2),
    line_amount numeric(18,2),
    currency varchar(10),
    allocated_order_amount numeric(18,2) not null,
    allocated_refund numeric(18,2) not null,
    allocated_commission numeric(18,2) not null,
    created_at timestamptz not null,
    primary key (conversion_id, line_id, is_placeholder)
);
create index idx_report_order_items_product on report_order_items(product_id);
create index idx_report_order_items_sku on report_order_items(sku);

create table report_click_facts (
    click_id uuid primary key,
    campaign_id uuid not null,
    publisher_id uuid not null,
    click_status integer not null,
    fraud_score numeric(8,4),
    clicked_at timestamptz not null,
    source varchar(200),
    sub_id varchar(200),
    source_snapshot_captured boolean not null,
    created_at timestamptz not null
);
create index idx_report_click_facts_period on report_click_facts(clicked_at);
create index idx_report_click_facts_campaign_period on report_click_facts(campaign_id, clicked_at);
create index idx_report_click_facts_publisher_period on report_click_facts(publisher_id, clicked_at);

create table report_order_pending (
    conversion_id uuid primary key,
    queued_at timestamptz not null default clock_timestamp(),
    next_attempt_at timestamptz not null default clock_timestamp(),
    attempts integer not null default 0,
    last_error text
);
create index idx_report_order_pending_due on report_order_pending(next_attempt_at, queued_at);

create function enqueue_report_order(p_conversion_id uuid) returns void language sql as $$
    insert into report_order_pending(conversion_id) values (p_conversion_id)
    on conflict (conversion_id) do update
    set next_attempt_at = clock_timestamp(), attempts = 0, last_error = null;
$$;

create function report_order_source_changed() returns trigger language plpgsql as $$
begin
    if tg_op <> 'INSERT' then
        perform enqueue_report_order(old.id);
    end if;
    if tg_op <> 'DELETE' and (tg_op = 'INSERT' or new.id <> old.id) then
        perform enqueue_report_order(new.id);
    end if;
    return null;
end;
$$;
create trigger report_order_changed after insert or update or delete on conversions
for each row execute function report_order_source_changed();

create function report_item_source_changed() returns trigger language plpgsql as $$
begin
    if tg_op <> 'INSERT' then
        perform enqueue_report_order(old.conversion_id);
    end if;
    if tg_op <> 'DELETE' and (tg_op = 'INSERT' or new.conversion_id <> old.conversion_id) then
        perform enqueue_report_order(new.conversion_id);
    end if;
    return null;
end;
$$;
create trigger report_item_changed after insert or update or delete on conversion_items
for each row execute function report_item_source_changed();

create function project_report_campaign() returns trigger language plpgsql as $$
begin
    insert into report_campaigns values (new.id, new.advertiser_id, new.campaign_code, new.name)
    on conflict (campaign_id) do update set advertiser_id = excluded.advertiser_id,
        campaign_code = excluded.campaign_code, campaign_name = excluded.campaign_name;
    return null;
end;
$$;
create trigger report_campaign_changed after insert or update of advertiser_id, campaign_code, name on campaigns
for each row execute function project_report_campaign();

create function project_report_partner() returns trigger language plpgsql as $$
begin
    insert into report_partners values (new.id, coalesce(nullif(new.display_name, ''), new.id::text))
    on conflict (partner_id) do update set partner_name = excluded.partner_name;
    return null;
end;
$$;
create trigger report_partner_changed after insert or update of display_name on users
for each row execute function project_report_partner();

create function project_report_click() returns trigger language plpgsql as $$
begin
    if tg_op = 'DELETE' then
        delete from report_click_facts where click_id = old.id;
    elsif new.is_deleted then
        delete from report_click_facts where click_id = new.id;
    else
        insert into report_click_facts values (new.id, new.campaign_id, new.publisher_id,
            new.status, new.fraud_score, new.clicked_at, new.source, new.sub_id,
            new.source_snapshot_captured, new.created_at)
        on conflict (click_id) do update set campaign_id = excluded.campaign_id,
            publisher_id = excluded.publisher_id, click_status = excluded.click_status,
            fraud_score = excluded.fraud_score, clicked_at = excluded.clicked_at,
            source = excluded.source, sub_id = excluded.sub_id,
            source_snapshot_captured = excluded.source_snapshot_captured, created_at = excluded.created_at;
    end if;
    return null;
end;
$$;
create trigger report_click_changed after insert or update or delete on clicks
for each row execute function project_report_click();

-- The queue row is locked by the caller. Concurrent source writes must enqueue
-- again before committing, so a change cannot be lost during replacement.
create function project_report_order(p_conversion_id uuid) returns void language plpgsql as $$
begin
    delete from report_orders where conversion_id = p_conversion_id;
    insert into report_orders
    select id, click_id, campaign_id, publisher_id, conversion_type_id, order_id,
        order_amount, commission_amount, refunded_amount, currency, fraud_score,
        status, converted_at, reviewed_at, created_at, clock_timestamp()
    from conversions where id = p_conversion_id and not is_deleted;

    -- All monetary allocations use the order currency. Original item values retain
    -- their own currency. Cumulative rounding guarantees exact reconciliation.
    insert into report_order_items
    with item_weights as (
        select ci.*, o.order_amount, o.refunded_amount, o.commission_amount,
            ci.currency = o.currency as eligible,
            sum(ci.line_amount) filter (where ci.currency = o.currency) over () as total_weight,
            count(*) filter (where ci.currency = o.currency) over () as eligible_count
        from conversion_items ci join report_orders o on o.conversion_id = ci.conversion_id
        where ci.conversion_id = p_conversion_id and not ci.is_deleted
    ), weights as (
        select *, case when not eligible then 0::numeric
            when total_weight > 0 then line_amount
            else 1::numeric end as weight,
            coalesce(nullif(total_weight, 0), nullif(eligible_count, 0), 1) as denominator
        from item_weights
    ), fractions as (
        select *, sum(weight) over (order by id rows unbounded preceding) as cumulative,
            coalesce(sum(weight) over (order by id rows between unbounded preceding and 1 preceding), 0) as preceding
        from weights
    )
    select conversion_id, id, false, product_id, sku, product_name, category,
        quantity, unit_price, discount_amount, line_amount, currency,
        round(order_amount * cumulative / denominator, 2) - round(order_amount * preceding / denominator, 2),
        round(refunded_amount * cumulative / denominator, 2) - round(refunded_amount * preceding / denominator, 2),
        round(commission_amount * cumulative / denominator, 2) - round(commission_amount * preceding / denominator, 2),
        created_at
    from fractions;

    insert into report_order_items
    select o.conversion_id, o.conversion_id, true, null, null, null, null, 0,
        null, null, null, null, o.order_amount, o.refunded_amount, o.commission_amount, o.created_at
    from report_orders o where o.conversion_id = p_conversion_id
      and not exists (select 1 from report_order_items i
        where i.conversion_id = o.conversion_id and i.currency = o.currency);
end;
$$;

create function process_report_orders(p_limit integer) returns integer language plpgsql as $$
declare
    pending record;
    processed integer := 0;
begin
    for pending in select conversion_id from report_order_pending
        where next_attempt_at <= clock_timestamp()
        order by next_attempt_at, queued_at, conversion_id
        limit p_limit for update skip locked
    loop
        begin
            perform project_report_order(pending.conversion_id);
            delete from report_order_pending where conversion_id = pending.conversion_id;
            processed := processed + 1;
        exception when others then
            update report_order_pending set attempts = attempts + 1,
                next_attempt_at = clock_timestamp() + least(attempts + 1, 60) * interval '5 seconds',
                last_error = sqlstate
            where conversion_id = pending.conversion_id;
        end;
    end loop;
    return processed;
end;
$$;

-- Initial history. New writes are captured by triggers installed above.
insert into report_campaigns select id, advertiser_id, campaign_code, name from campaigns;
insert into report_partners select id, coalesce(nullif(display_name, ''), id::text) from users;
insert into report_click_facts select id, campaign_id, publisher_id, status, fraud_score,
    clicked_at, source, sub_id, source_snapshot_captured, created_at from clicks where not is_deleted;
insert into report_order_pending(conversion_id) select id from conversions where not is_deleted
on conflict (conversion_id) do nothing;

-- Existing report endpoints and export use only reporting tables.
create or replace view vw_report_clicks as
select f.click_id, f.campaign_id, c.advertiser_id, f.publisher_id, f.click_status,
    f.fraud_score, f.clicked_at, f.source, f.sub_id, f.source_snapshot_captured, f.created_at
from report_click_facts f join report_campaigns c using (campaign_id);

create or replace view vw_report_conversions as
select o.conversion_id, o.click_id, o.campaign_id, c.advertiser_id, o.publisher_id,
    o.conversion_type_id, o.order_id, o.order_amount, o.currency, o.commission_amount,
    o.fraud_score, o.conversion_status, o.converted_at, o.reviewed_at, o.refunded_amount,
    o.created_at, o.projected_at
from report_orders o join report_campaigns c using (campaign_id);

create or replace view vw_report_conversion_items as
select i.line_id as conversion_item_id, o.conversion_id, o.click_id, o.campaign_id,
    c.advertiser_id, o.publisher_id, o.conversion_type_id, o.order_id, o.order_amount,
    o.commission_amount, o.fraud_score, o.conversion_status, o.converted_at,
    i.product_id, coalesce(i.product_id::text, i.sku) as product_key, i.sku,
    i.product_name, i.category, i.quantity, i.unit_price, i.discount_amount, i.line_amount,
    i.currency, i.created_at, o.created_at as order_created_at
from report_order_items i join report_orders o using (conversion_id)
join report_campaigns c using (campaign_id) where not i.is_placeholder;

create view vw_report_revenue_lines as
select o.conversion_id, i.line_id, i.is_placeholder, o.order_id, o.converted_at,
    o.campaign_id, c.campaign_code, c.campaign_name, c.advertiser_id,
    a.partner_name as advertiser_name, o.publisher_id,
    coalesce(p.partner_name, 'Chưa có publisher') as publisher_name,
    o.conversion_status, o.currency, i.product_id,
    case when i.is_placeholder then 'unallocated' when i.product_id is not null then i.product_id::text
        else 'sku:' || c.advertiser_id::text || ':' || i.sku end as product_key,
    i.sku, coalesce(i.product_name, 'Giá trị đơn chưa phân bổ') as product_name, i.category,
    i.quantity, i.unit_price, i.discount_amount, i.line_amount, i.currency as item_currency,
    i.allocated_order_amount as order_amount, i.allocated_refund as refunded_amount,
    case when o.conversion_status in (2,5,8) then i.allocated_order_amount else 0 end as revenue,
    case when o.conversion_status in (2,5,8) then i.allocated_commission else 0 end as commission,
    o.created_at, o.projected_at
from report_orders o join report_order_items i using (conversion_id)
join report_campaigns c using (campaign_id)
left join report_partners a on a.partner_id = c.advertiser_id
left join report_partners p on p.partner_id = o.publisher_id;
