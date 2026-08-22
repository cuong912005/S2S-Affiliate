alter table users
    add column if not exists token_version integer not null default 1;

update users
set token_version = 1
where token_version is null;
