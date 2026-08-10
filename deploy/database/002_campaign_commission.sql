create table if not exists campaigns
(
    id uuid primary key,
    advertiser_id uuid not null references users(id),
    campaign_code varchar(80) not null unique,
    name varchar(200) not null,
    landing_url varchar(1000) not null,
    status integer not null,
    commission_type integer not null,
    commission_value numeric(18, 2) not null,
    start_date date not null,
    end_date date,
    postback_api_key_hash varchar(500),
    postback_secret varchar(500),
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_campaigns_commission_value_non_negative check (commission_value >= 0),
    constraint ck_campaigns_date_range check (end_date is null or end_date >= start_date)
);

create index if not exists idx_campaigns_advertiser on campaigns(advertiser_id);
create index if not exists idx_campaigns_campaign_code on campaigns(campaign_code);
create index if not exists idx_campaigns_status on campaigns(status);
create index if not exists idx_campaigns_start_date on campaigns(start_date);
