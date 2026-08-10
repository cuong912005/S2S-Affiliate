create table if not exists tracking_links
(
    id uuid primary key,
    campaign_id uuid not null references campaigns(id),
    publisher_id uuid not null references users(id),
    tracking_code varchar(80) not null unique,
    source varchar(200),
    sub_id varchar(200),
    status integer not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_tracking_links_campaign on tracking_links(campaign_id);
create index if not exists idx_tracking_links_publisher on tracking_links(publisher_id);
create index if not exists idx_tracking_links_status on tracking_links(status);

create table if not exists clicks
(
    id uuid primary key,
    tracking_link_id uuid not null references tracking_links(id),
    campaign_id uuid not null references campaigns(id),
    publisher_id uuid not null references users(id),
    click_code varchar(80) not null unique,
    ip_address varchar(100),
    user_agent varchar(1000),
    referrer varchar(1000),
    fraud_score numeric(8, 4),
    status integer not null,
    clicked_at timestamp with time zone not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);

create index if not exists idx_clicks_tracking_link on clicks(tracking_link_id);
create index if not exists idx_clicks_campaign on clicks(campaign_id);
create index if not exists idx_clicks_publisher on clicks(publisher_id);
create index if not exists idx_clicks_clicked_at on clicks(clicked_at);
create index if not exists idx_clicks_status on clicks(status);
