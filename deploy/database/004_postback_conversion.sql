alter table campaigns
    add column if not exists campaign_code varchar(80);

alter table campaigns
    add column if not exists postback_api_key_hash varchar(500);

alter table campaigns
    add column if not exists postback_secret varchar(500);

create unique index if not exists idx_campaigns_campaign_code_unique
    on campaigns(campaign_code)
    where campaign_code is not null;

create table if not exists conversions
(
    id uuid primary key,
    click_id uuid references clicks(id),
    campaign_id uuid not null references campaigns(id),
    publisher_id uuid references users(id),
    order_id varchar(120) not null,
    order_amount numeric(18, 2) not null,
    currency varchar(10) not null,
    commission_amount numeric(18, 2) not null,
    fraud_score numeric(8, 4) not null default 0,
    status integer not null,
    converted_at timestamp with time zone not null,
    metadata_json text,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_conversions_order_amount_non_negative check (order_amount >= 0),
    constraint ck_conversions_commission_amount_non_negative check (commission_amount >= 0)
);

create unique index if not exists idx_conversions_campaign_order
    on conversions(campaign_id, order_id)
    where is_deleted = false;

create index if not exists idx_conversions_click on conversions(click_id);
create index if not exists idx_conversions_campaign on conversions(campaign_id);
create index if not exists idx_conversions_publisher on conversions(publisher_id);
create index if not exists idx_conversions_status on conversions(status);
create index if not exists idx_conversions_converted_at on conversions(converted_at);
