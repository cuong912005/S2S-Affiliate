create table if not exists conversion_items
(
    id uuid primary key,
    conversion_id uuid not null references conversions(id),
    product_id uuid references products(id),
    sku varchar(100) not null,
    product_name varchar(250) not null,
    category varchar(150),
    quantity integer not null,
    unit_price numeric(18, 2) not null,
    discount_amount numeric(18, 2) not null default 0,
    line_amount numeric(18, 2) not null,
    currency varchar(10) not null,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea,
    constraint ck_conversion_items_quantity_positive check (quantity > 0),
    constraint ck_conversion_items_unit_price_non_negative check (unit_price >= 0),
    constraint ck_conversion_items_discount_non_negative check (discount_amount >= 0),
    constraint ck_conversion_items_line_amount_non_negative check (line_amount >= 0)
);

create index if not exists idx_conversion_items_conversion on conversion_items(conversion_id);
create index if not exists idx_conversion_items_product on conversion_items(product_id);
create index if not exists idx_conversion_items_sku on conversion_items(sku);
create index if not exists idx_conversion_items_category on conversion_items(category);

insert into conversion_items
(
    id, conversion_id, product_id, sku, product_name, category, quantity,
    unit_price, discount_amount, line_amount, currency, created_at, created_by,
    updated_at, updated_by, is_deleted, row_version
)
select
    gen_random_uuid(), cv.id, cv.product_id, cv.product_sku, cv.product_name, p.category,
    cv.quantity, coalesce(cv.unit_price, cv.order_amount / nullif(cv.quantity, 0)), 0,
    coalesce(cv.unit_price * cv.quantity, cv.order_amount), cv.currency,
    cv.created_at, cv.created_by, cv.updated_at, cv.updated_by, false, null
from conversions cv
left join products p on p.id = cv.product_id
where cv.product_sku is not null
  and cv.product_name is not null
  and cv.quantity > 0
  and not exists (
      select 1 from conversion_items ci where ci.conversion_id = cv.id and ci.is_deleted = false
  );
