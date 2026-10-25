-- 0022 inserts two columns in the middle of an existing view. PostgreSQL
-- cannot change that column order through CREATE OR REPLACE VIEW.
-- Rebuild the view transactionally before 0022, keeping historical checksums.
-- DROP uses RESTRICT: unexpected dependencies fail and roll back this migration.
create temporary table conversion_view_metadata on commit drop as
select pg_get_userbyid(c.relowner) as owner_name,
       obj_description(c.oid, 'pg_class') as view_comment,
       c.relacl as view_acl
from pg_class c
join pg_namespace n on n.oid = c.relnamespace
where n.nspname = 'public' and c.relname = 'vw_core_conversions'
  and c.relkind = 'v';

drop view public.vw_core_conversions;

-- @include ../../database/021_fraud_result_projection.sql

do $restore$
declare
    metadata record;
    permission record;
    grantee_name text;
begin
    select * into strict metadata from conversion_view_metadata;
    for permission in select * from aclexplode(metadata.view_acl) loop
        grantee_name := case when permission.grantee = 0 then 'PUBLIC'
                            else quote_ident(pg_get_userbyid(permission.grantee)) end;
        execute format('grant %s on public.vw_core_conversions to %s%s',
            permission.privilege_type, grantee_name,
            case when permission.is_grantable then ' with grant option' else '' end);
    end loop;
    execute format('comment on view public.vw_core_conversions is %L', metadata.view_comment);
    execute format('alter view public.vw_core_conversions owner to %I', metadata.owner_name);
end;
$restore$;
