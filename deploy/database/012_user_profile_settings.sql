alter table users add column if not exists phone_number varchar(30);
alter table users add column if not exists company_name varchar(200);

create table if not exists user_settings
(
    id uuid primary key,
    user_id uuid not null unique references users(id),
    locale varchar(20) not null default 'vi-VN',
    timezone varchar(80) not null default 'Asia/Ho_Chi_Minh',
    email_notifications_enabled boolean not null default true,
    weekly_report_enabled boolean not null default true,
    product_updates_enabled boolean not null default false,
    created_at timestamp with time zone not null,
    created_by uuid,
    updated_at timestamp with time zone,
    updated_by uuid,
    is_deleted boolean not null default false,
    row_version bytea
);
