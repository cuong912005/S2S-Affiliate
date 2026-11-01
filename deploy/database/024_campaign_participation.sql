-- Expand and backfill in the migrator transaction before deploying membership readers.
alter table campaigns add column if not exists participation_mode integer not null default 0;
alter table campaigns add column if not exists terms_version integer not null default 1;

create table if not exists campaign_terms (
    campaign_id uuid not null references campaigns(id), version integer not null,
    content text not null, created_at timestamptz not null default now(), created_by uuid,
    primary key (campaign_id,version), check (version > 0), check (length(content) between 1 and 20000)
);
create or replace function campaign_terms_immutable() returns trigger language plpgsql as $$
begin raise exception 'campaign terms are immutable'; end $$;
drop trigger if exists campaign_terms_immutable on campaign_terms;
create trigger campaign_terms_immutable before update or delete on campaign_terms
    for each row execute function campaign_terms_immutable();

insert into campaign_terms(campaign_id,version,content)
select id,terms_version,'Tuân thủ điều khoản chiến dịch, sử dụng nguồn truy cập hợp lệ và không gian lận.' from campaigns
on conflict do nothing;
create or replace function campaign_initial_terms() returns trigger language plpgsql as $$
begin
    insert into campaign_terms(campaign_id,version,content,created_by)
    values(new.id,new.terms_version,'Tuân thủ điều khoản chiến dịch, sử dụng nguồn truy cập hợp lệ và không gian lận.',new.created_by);
    return new;
end $$;
drop trigger if exists campaign_initial_terms on campaigns;
create trigger campaign_initial_terms after insert on campaigns for each row execute function campaign_initial_terms();

create table if not exists campaign_applications (
    id uuid primary key, campaign_id uuid not null references campaigns(id), publisher_id uuid not null references users(id),
    channel_url varchar(1000) not null, traffic_type varchar(100) not null, terms_version integer not null,
    status integer not null default 0 check(status between 0 and 3), submitted_at timestamptz not null,
    reviewed_by uuid, reviewed_at timestamptz, reason varchar(2000),
    created_at timestamptz not null, created_by uuid, updated_at timestamptz, updated_by uuid,
    is_deleted boolean not null default false, row_version bytea,
    foreign key(campaign_id,terms_version) references campaign_terms(campaign_id,version)
);
create unique index if not exists ux_campaign_application_pending on campaign_applications(campaign_id,publisher_id)
    where status=0 and is_deleted=false;
create index if not exists ix_campaign_application_publisher on campaign_applications(publisher_id,submitted_at desc);
create index if not exists ix_campaign_application_queue on campaign_applications(campaign_id,status,submitted_at);

create table if not exists campaign_memberships (
    id uuid primary key, campaign_id uuid not null references campaigns(id), publisher_id uuid not null references users(id),
    status integer not null default 0 check(status between 0 and 2), origin varchar(30) not null,
    terms_version integer not null, reason varchar(2000),
    created_at timestamptz not null, created_by uuid, updated_at timestamptz, updated_by uuid,
    is_deleted boolean not null default false, row_version bytea,
    unique(campaign_id,publisher_id), foreign key(campaign_id,terms_version) references campaign_terms(campaign_id,version)
);
create index if not exists ix_campaign_membership_publisher on campaign_memberships(publisher_id,status);

-- Only effective legacy links establish access. Deleted/disabled links remain available
-- for a separate operator review; they never silently restore a suspended membership.
insert into campaign_memberships(id,campaign_id,publisher_id,status,origin,terms_version,created_at,row_version)
select gen_random_uuid(),l.campaign_id,l.publisher_id,0,'Legacy',c.terms_version,now(),decode(md5(random()::text),'hex')
from tracking_links l join campaigns c on c.id=l.campaign_id
where l.is_deleted=false and l.status=1 and c.is_deleted=false
group by l.campaign_id,l.publisher_id,c.terms_version
on conflict(campaign_id,publisher_id) do nothing;

create table if not exists campaign_participation_commands (
    actor_id uuid not null, idempotency_key varchar(100) not null, request_hash varchar(64) not null,
    response_json jsonb not null, created_at timestamptz not null default now(),
    primary key(actor_id,idempotency_key)
);

-- Append to the stable view contract without reordering existing columns.
create or replace view vw_core_campaigns as
select id,advertiser_id,campaign_code,name,landing_url,status,commission_type,commission_value,
    start_date,end_date,postback_api_key_hash,postback_secret,created_at,created_by,updated_at,updated_by,
    is_deleted,row_version,participation_mode,terms_version from campaigns where is_deleted=false;
