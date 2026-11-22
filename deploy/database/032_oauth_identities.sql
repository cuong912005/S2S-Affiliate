-- External identities are explicitly linked by an authenticated account owner.
create table if not exists user_external_identities (
    provider varchar(32) not null,
    subject varchar(255) not null,
    user_id uuid not null references users(id),
    email varchar(320) not null,
    linked_at timestamptz not null default now(),
    primary key (provider, subject),
    unique (user_id, provider)
);

-- Store only a hash of the one-use handoff code. No provider tokens are stored.
create table if not exists oauth_login_tickets (
    code_hash varchar(64) primary key,
    code_challenge varchar(43) not null,
    subject varchar(255) not null,
    email varchar(320) not null,
    link_user_id uuid null references users(id),
    link_token_version integer null,
    expires_at timestamptz not null,
    check ((link_user_id is null) = (link_token_version is null))
);
create index if not exists ix_oauth_login_tickets_expiry on oauth_login_tickets(expires_at);
