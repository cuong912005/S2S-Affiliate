create table if not exists products
(
    id uuid primary key,
    advertiser_id uuid not null references users(id),
    sku varchar(100) not null,
    name varchar(250) not null,
    description varchar(2000),
    category varchar(150),
    unit_price numeric(18, 2) not null,
    currency varchar(10) not null,
    image_url varchar(1000),
    product_url varchar(1000),
    is_active boolean not null default true,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_products_unit_price_non_negative check (unit_price >= 0)
);

create unique index if not exists idx_products_advertiser_sku_unique
    on products(advertiser_id, lower(sku)) where is_deleted = false;
create index if not exists idx_products_advertiser on products(advertiser_id);
create index if not exists idx_products_category on products(category);
create index if not exists idx_products_active on products(is_active);

create table if not exists conversion_types
(
    id uuid primary key,
    advertiser_id uuid not null references users(id),
    code varchar(80) not null,
    name varchar(200) not null,
    description varchar(1000),
    category varchar(80) not null,
    attribution_window_days integer not null default 30,
    default_value numeric(18, 2),
    currency varchar(10),
    is_active boolean not null default true,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_conversion_types_attribution_window check (attribution_window_days between 1 and 365),
    constraint ck_conversion_types_default_value check (default_value is null or default_value >= 0)
);

create unique index if not exists idx_conversion_types_advertiser_code_unique
    on conversion_types(advertiser_id, lower(code)) where is_deleted = false;
create index if not exists idx_conversion_types_advertiser on conversion_types(advertiser_id);
create index if not exists idx_conversion_types_category on conversion_types(category);
create index if not exists idx_conversion_types_active on conversion_types(is_active);

alter table conversions add column if not exists conversion_type_id uuid references conversion_types(id);
alter table conversions add column if not exists product_id uuid references products(id);
alter table conversions add column if not exists product_sku varchar(100);
alter table conversions add column if not exists product_name varchar(250);
alter table conversions add column if not exists quantity integer not null default 1;
alter table conversions add column if not exists unit_price numeric(18, 2);

create index if not exists idx_conversions_conversion_type on conversions(conversion_type_id);
create index if not exists idx_conversions_product on conversions(product_id);

alter table conversions drop constraint if exists ck_conversions_quantity_positive;
alter table conversions add constraint ck_conversions_quantity_positive check (quantity > 0);
alter table conversions drop constraint if exists ck_conversions_unit_price_non_negative;
alter table conversions add constraint ck_conversions_unit_price_non_negative check (unit_price is null or unit_price >= 0);
