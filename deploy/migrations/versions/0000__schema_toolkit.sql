-- The migration toolkit is deliberately installed before application migrations.
-- Every mutating helper below is strict: an unexpected current schema raises an
-- exception instead of trying to converge it implicitly.

create schema if not exists "schema";

create table if not exists "schema".migration_history
(
    version varchar(128) primary key,
    name varchar(255) not null,
    checksum char(64) not null,
    applied_at timestamp with time zone not null default clock_timestamp(),
    duration_ms bigint not null default 0,
    application varchar(200) not null default current_setting('application_name', true)
);

create table if not exists "schema".ddl_audit
(
    id bigserial primary key,
    operation varchar(100) not null,
    object_schema varchar(128) not null,
    object_name varchar(255) not null,
    details jsonb not null default '{}'::jsonb,
    executed_at timestamp with time zone not null default clock_timestamp(),
    executed_by varchar(128) not null default current_user
);

create index if not exists ix_ddl_audit_executed_at
    on "schema".ddl_audit(executed_at desc);

create or replace function "schema"._assert_identifier(p_value text, p_label text)
returns void
language plpgsql
as $$
begin
    if p_value is null or p_value !~ '^[a-z_][a-z0-9_]*$' then
        raise exception 'Invalid % identifier: %', p_label, coalesce(p_value, '<null>')
            using errcode = '22023';
    end if;
end;
$$;

create or replace function "schema"._assert_expression(p_value text, p_label text)
returns void
language plpgsql
as $$
begin
    if p_value is null or length(btrim(p_value)) = 0 then
        raise exception '% must not be empty', p_label using errcode = '22023';
    end if;
    if p_value ~ ';|--|/\*|\*/' then
        raise exception '% contains a statement separator or comment token', p_label
            using errcode = '22023';
    end if;
end;
$$;

create or replace function "schema"._assert_type(p_value text, p_label text)
returns void
language plpgsql
as $$
begin
    if p_value is null
       or p_value !~ '^[a-zA-Z_][a-zA-Z0-9_]*(\s+(with|without)\s+time\s+zone|\s+precision)?(\s*\(\s*[0-9]+(\s*,\s*[0-9]+)?\s*\))?(\s*\[\s*\])?$' then
        raise exception 'Invalid %: %', p_label, coalesce(p_value, '<null>') using errcode = '22023';
    end if;
end;
$$;

create or replace function "schema"._assert_table(p_schema text, p_table text)
returns void
language plpgsql
as $$
declare
    v_kind "char";
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');

    select c.relkind
      into v_kind
      from pg_class c
      join pg_namespace n on n.oid = c.relnamespace
     where n.nspname = p_schema and c.relname = p_table;

    if v_kind is null then
        raise exception 'Expected table %.% does not exist', p_schema, p_table
            using errcode = '42P01';
    end if;
    if v_kind not in ('r', 'p') then
        raise exception 'Expected %.% to be a regular or partitioned table, found relkind %',
            p_schema, p_table, v_kind using errcode = '42809';
    end if;
end;
$$;

create or replace function "schema"._lock(p_identity text)
returns void
language plpgsql
as $$
begin
    perform pg_advisory_xact_lock(hashtextextended(p_identity, 0));
end;
$$;

create or replace function "schema"._audit(
    p_operation text,
    p_schema text,
    p_object text,
    p_details jsonb default '{}'::jsonb)
returns void
language sql
as $$
    insert into "schema".ddl_audit(operation, object_schema, object_name, details)
    values ($1, $2, $3, coalesce($4, '{}'::jsonb));
$$;

create or replace function "schema"._column(
    p_schema text,
    p_table text,
    p_column text,
    out p_type text,
    out p_nullable boolean,
    out p_default text)
returns record
language plpgsql
as $$
begin
    select format_type(a.atttypid, a.atttypmod),
           not a.attnotnull,
           pg_get_expr(d.adbin, d.adrelid)
      into p_type, p_nullable, p_default
      from pg_attribute a
      join pg_class c on c.oid = a.attrelid
      join pg_namespace n on n.oid = c.relnamespace
      left join pg_attrdef d on d.adrelid = a.attrelid and d.adnum = a.attnum
     where n.nspname = p_schema
       and c.relname = p_table
       and a.attname = p_column
       and a.attnum > 0
       and not a.attisdropped;
end;
$$;

create or replace function "schema"._same_expression(p_left text, p_right text)
returns boolean
language sql
immutable
as $$
    select case
        when $1 is null and $2 is null then true
        when $1 is null or $2 is null then false
        else regexp_replace(lower(btrim($1)), '\s+', '', 'g')
           = regexp_replace(lower(btrim($2)), '\s+', '', 'g')
    end;
$$;

create or replace function "schema".add_column(
    p_schema text,
    p_table text,
    p_column text,
    p_type text,
    p_nullable boolean default true,
    p_default text default null)
returns void
language plpgsql
as $$
declare
    v_type text;
    v_nullable boolean;
    v_default text;
    v_has_rows boolean;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_column, 'column');
    perform "schema"._assert_type(p_type, 'type');
    if p_default is not null then perform "schema"._assert_expression(p_default, 'default'); end if;
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('column:%I.%I.%I', p_schema, p_table, p_column));

    select c.p_type, c.p_nullable, c.p_default
      into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;

    if v_type is not null then
        if lower(btrim(v_type)) <> lower(btrim(p_type))
           or v_nullable is distinct from p_nullable
           or not "schema"._same_expression(v_default, p_default) then
            raise exception 'Column %.%.% exists but does not match the declared contract (actual type %, nullable %, default %)',
                p_schema, p_table, p_column, v_type, v_nullable, v_default using errcode = 'P0001';
        end if;
        perform "schema"._audit('validate_column', p_schema, p_table,
            jsonb_build_object('column', p_column, 'type', p_type, 'nullable', p_nullable, 'default', p_default));
        return;
    end if;

    if not p_nullable and p_default is null then
        execute format('select exists (select 1 from %I.%I)', p_schema, p_table) into v_has_rows;
        if v_has_rows then
            raise exception 'Cannot add NOT NULL column %.%.% without a default to a non-empty table',
                p_schema, p_table, p_column using errcode = '23502';
        end if;
    end if;

    execute format('alter table %I.%I add column %I %s%s%s',
        p_schema, p_table, p_column, p_type,
        case when not p_nullable then ' not null' else '' end,
        case when p_default is not null then format(' default %s', p_default) else '' end);

    select c.p_type, c.p_nullable, c.p_default
      into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;
    if lower(btrim(v_type)) <> lower(btrim(p_type))
       or v_nullable is distinct from p_nullable
       or not "schema"._same_expression(v_default, p_default) then
        raise exception 'Post-DDL verification failed for %.%.%', p_schema, p_table, p_column;
    end if;
    perform "schema"._audit('add_column', p_schema, p_table,
        jsonb_build_object('column', p_column, 'type', p_type, 'nullable', p_nullable, 'default', p_default));
end;
$$;

create or replace function "schema".alter_column_type(
    p_schema text,
    p_table text,
    p_column text,
    p_expected_type text,
    p_new_type text,
    p_using_expression text default null)
returns void
language plpgsql
as $$
declare
    v_type text;
    v_nullable boolean;
    v_default text;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_column, 'column');
    perform "schema"._assert_type(p_expected_type, 'expected type');
    perform "schema"._assert_type(p_new_type, 'new type');
    if p_using_expression is null then
        raise exception 'Changing %.%.% requires an explicit USING expression; implicit casts are forbidden',
            p_schema, p_table, p_column using errcode = 'P0001';
    end if;
    perform "schema"._assert_expression(p_using_expression, 'using expression');
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('column:%I.%I.%I', p_schema, p_table, p_column));
    select c.p_type, c.p_nullable, c.p_default into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;
    if v_type is null then
        raise exception 'Column %.%.% does not exist', p_schema, p_table, p_column using errcode = '42703';
    end if;
    if lower(btrim(v_type)) = lower(btrim(p_new_type)) then
        perform "schema"._audit('validate_column_type', p_schema, p_table, jsonb_build_object('column', p_column, 'type', p_new_type));
        return;
    end if;
    if lower(btrim(v_type)) <> lower(btrim(p_expected_type)) then
        raise exception 'Column %.%.% has type %, expected %; refusing to convert it',
            p_schema, p_table, p_column, v_type, p_expected_type using errcode = 'P0001';
    end if;

    execute format('alter table %I.%I alter column %I type %s using %s',
        p_schema, p_table, p_column, p_new_type, p_using_expression);
    select c.p_type into v_type from "schema"._column(p_schema, p_table, p_column) c;
    if lower(btrim(v_type)) <> lower(btrim(p_new_type)) then
        raise exception 'Post-DDL verification failed for %.%.%', p_schema, p_table, p_column;
    end if;
    perform "schema"._audit('alter_column_type', p_schema, p_table,
        jsonb_build_object('column', p_column, 'from', p_expected_type, 'to', p_new_type));
end;
$$;

create or replace function "schema".set_column_nullable(
    p_schema text,
    p_table text,
    p_column text,
    p_expected_nullable boolean,
    p_nullable boolean)
returns void
language plpgsql
as $$
declare
    v_type text;
    v_nullable boolean;
    v_default text;
    v_null_count bigint;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_column, 'column');
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('column:%I.%I.%I', p_schema, p_table, p_column));
    select c.p_type, c.p_nullable, c.p_default into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;
    if v_type is null then raise exception 'Column %.%.% does not exist', p_schema, p_table, p_column using errcode = '42703'; end if;
    if v_nullable is distinct from p_expected_nullable then
        raise exception 'Column %.%.% has nullable=% but expected=%; refusing to alter it',
            p_schema, p_table, p_column, v_nullable, p_expected_nullable using errcode = 'P0001';
    end if;
    if v_nullable = p_nullable then
        perform "schema"._audit('validate_column_nullable', p_schema, p_table, jsonb_build_object('column', p_column, 'nullable', p_nullable));
        return;
    end if;
    if not p_nullable then
        execute format('select count(*) from %I.%I where %I is null', p_schema, p_table, p_column) into v_null_count;
        if v_null_count > 0 then
            raise exception 'Cannot set %.%.% NOT NULL: % null row(s) remain',
                p_schema, p_table, p_column, v_null_count using errcode = '23502';
        end if;
        execute format('alter table %I.%I alter column %I set not null', p_schema, p_table, p_column);
    else
        execute format('alter table %I.%I alter column %I drop not null', p_schema, p_table, p_column);
    end if;
    select c.p_nullable into v_nullable from "schema"._column(p_schema, p_table, p_column) c;
    if v_nullable is distinct from p_nullable then raise exception 'Post-DDL verification failed for %.%.%', p_schema, p_table, p_column; end if;
    perform "schema"._audit('set_column_nullable', p_schema, p_table,
        jsonb_build_object('column', p_column, 'nullable', p_nullable));
end;
$$;

create or replace function "schema".set_column_default(
    p_schema text,
    p_table text,
    p_column text,
    p_expected_default text,
    p_default text)
returns void
language plpgsql
as $$
declare
    v_type text;
    v_nullable boolean;
    v_default text;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_column, 'column');
    if p_default is not null then perform "schema"._assert_expression(p_default, 'default'); end if;
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('column:%I.%I.%I', p_schema, p_table, p_column));
    select c.p_type, c.p_nullable, c.p_default into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;
    if v_type is null then raise exception 'Column %.%.% does not exist', p_schema, p_table, p_column using errcode = '42703'; end if;
    if not "schema"._same_expression(v_default, p_expected_default) then
        raise exception 'Column %.%.% has default %, expected %; refusing to replace it',
            p_schema, p_table, p_column, v_default, p_expected_default using errcode = 'P0001';
    end if;
    if "schema"._same_expression(v_default, p_default) then
        perform "schema"._audit('validate_column_default', p_schema, p_table, jsonb_build_object('column', p_column, 'default', p_default));
        return;
    end if;
    if p_default is null then
        execute format('alter table %I.%I alter column %I drop default', p_schema, p_table, p_column);
    else
        execute format('alter table %I.%I alter column %I set default %s', p_schema, p_table, p_column, p_default);
    end if;
    select c.p_default into v_default from "schema"._column(p_schema, p_table, p_column) c;
    if not "schema"._same_expression(v_default, p_default) then raise exception 'Post-DDL verification failed for %.%.%', p_schema, p_table, p_column; end if;
    perform "schema"._audit('set_column_default', p_schema, p_table,
        jsonb_build_object('column', p_column, 'default', p_default));
end;
$$;

create or replace function "schema".drop_column(
    p_schema text,
    p_table text,
    p_column text,
    p_expected_type text)
returns void
language plpgsql
as $$
declare
    v_type text;
    v_nullable boolean;
    v_default text;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_column, 'column');
    perform "schema"._assert_type(p_expected_type, 'expected type');
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('column:%I.%I.%I', p_schema, p_table, p_column));
    select c.p_type, c.p_nullable, c.p_default into v_type, v_nullable, v_default
      from "schema"._column(p_schema, p_table, p_column) c;
    if v_type is null then raise exception 'Column %.%.% does not exist; refusing destructive drift', p_schema, p_table, p_column using errcode = '42703'; end if;
    if lower(btrim(v_type)) <> lower(btrim(p_expected_type)) then
        raise exception 'Column %.%.% has type %, expected %; refusing to drop it', p_schema, p_table, p_column, v_type, p_expected_type using errcode = 'P0001';
    end if;
    execute format('alter table %I.%I drop column %I', p_schema, p_table, p_column);
    if exists (select 1 from pg_attribute a join pg_class c on c.oid = a.attrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_table and a.attname = p_column and not a.attisdropped) then
        raise exception 'Post-DDL verification failed: %.%.% still exists', p_schema, p_table, p_column;
    end if;
    perform "schema"._audit('drop_column', p_schema, p_table, jsonb_build_object('column', p_column, 'expected_type', p_expected_type));
end;
$$;

create or replace function "schema".create_index(
    p_schema text,
    p_table text,
    p_index text,
    p_columns text[],
    p_unique boolean default false,
    p_concurrently boolean default false)
returns void
language plpgsql
as $$
declare
    v_index_oid oid;
    v_table_oid oid;
    v_unique boolean;
    v_column_count integer;
    v_column text;
    v_columns text;
    v_actual_columns smallint[];
    v_expected_columns smallint[];
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_table, 'table');
    perform "schema"._assert_identifier(p_index, 'index');
    if p_columns is null or cardinality(p_columns) = 0 then raise exception 'Index %.% must contain at least one column', p_schema, p_index using errcode = '22023'; end if;
    foreach v_column in array p_columns loop perform "schema"._assert_identifier(v_column, 'index column'); end loop;
    select array_agg(a.attnum order by x.ordinality)
      into v_expected_columns
      from unnest(p_columns) with ordinality x(name, ord)
      join pg_attribute a on a.attrelid = (select c.oid from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_table)
                         and a.attname = x.name and a.attnum > 0 and not a.attisdropped;
    if v_expected_columns is null or cardinality(v_expected_columns) <> cardinality(p_columns) then
        raise exception 'Index %.% references a column that does not exist on %.%', p_schema, p_index, p_schema, p_table using errcode = '42703';
    end if;
    if p_concurrently then raise exception 'CREATE INDEX CONCURRENTLY is not allowed inside a transactional migration'; end if;
    perform "schema"._assert_table(p_schema, p_table);
    perform "schema"._lock(format('index:%I.%I', p_schema, p_index));
    select c.oid, i.indisunique, i.indnkeyatts, c2.oid
      into v_index_oid, v_unique, v_column_count, v_table_oid
      from pg_class c join pg_namespace n on n.oid = c.relnamespace
      join pg_index i on i.indexrelid = c.oid
      join pg_class c2 on c2.oid = i.indrelid
     where n.nspname = p_schema and c.relname = p_index;
    select c.oid into v_table_oid from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_table;
    if v_index_oid is not null then
        select i.indkey::smallint[] into v_actual_columns from pg_index i where i.indexrelid = v_index_oid;
        if v_unique is distinct from p_unique or v_table_oid is distinct from (select c.oid from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_table) or v_column_count <> cardinality(p_columns) or v_actual_columns[1:v_column_count] <> v_expected_columns then
            raise exception 'Index %.% exists but does not match its declared contract', p_schema, p_index using errcode = 'P0001';
        end if;
        perform "schema"._audit('validate_index', p_schema, p_table, jsonb_build_object('index', p_index, 'columns', p_columns, 'unique', p_unique));
        return;
    end if;
    select string_agg(format('%I', x), ', ') into v_columns from unnest(p_columns) x;
    execute format('create %s index %I on %I.%I (%s)', case when p_unique then 'unique' else '' end, p_index, p_schema, p_table, v_columns);
    if not exists (select 1 from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_index and c.relkind = 'i') then raise exception 'Post-DDL verification failed for index %.%', p_schema, p_index; end if;
    perform "schema"._audit('create_index', p_schema, p_table, jsonb_build_object('index', p_index, 'columns', p_columns, 'unique', p_unique));
end;
$$;

create or replace function "schema".drop_index(
    p_schema text,
    p_index text,
    p_expected_table text default null)
returns void
language plpgsql
as $$
declare
    v_table text;
begin
    perform "schema"._assert_identifier(p_schema, 'schema');
    perform "schema"._assert_identifier(p_index, 'index');
    if p_expected_table is not null then perform "schema"._assert_identifier(p_expected_table, 'expected table'); end if;
    perform "schema"._lock(format('index:%I.%I', p_schema, p_index));
    select c2.relname into v_table
      from pg_class c join pg_namespace n on n.oid = c.relnamespace
      join pg_index i on i.indexrelid = c.oid join pg_class c2 on c2.oid = i.indrelid
     where n.nspname = p_schema and c.relname = p_index and c.relkind = 'i';
    if v_table is null then raise exception 'Index %.% does not exist; refusing destructive drift', p_schema, p_index using errcode = '42704'; end if;
    if p_expected_table is not null and v_table <> p_expected_table then raise exception 'Index %.% belongs to table %, expected %', p_schema, p_index, v_table, p_expected_table using errcode = 'P0001'; end if;
    execute format('drop index %I.%I', p_schema, p_index);
    if exists (select 1 from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname = p_schema and c.relname = p_index and c.relkind = 'i') then raise exception 'Post-DDL verification failed for index %.%', p_schema, p_index; end if;
    perform "schema"._audit('drop_index', p_schema, p_index, jsonb_build_object('expected_table', p_expected_table));
end;
$$;

create or replace function "schema"._constraint_columns(p_table_oid oid, p_columns text[])
returns smallint[]
language plpgsql
as $$
declare
    v_result smallint[];
    v_column text;
begin
    foreach v_column in array p_columns loop
        select array_append(coalesce(v_result, '{}'::smallint[]), a.attnum)
          into v_result from pg_attribute a where a.attrelid = p_table_oid and a.attname = v_column and a.attnum > 0 and not a.attisdropped;
        if v_result is null or v_result[array_length(v_result, 1)] is null then raise exception 'Column % is not present on constraint table', v_column using errcode = '42703'; end if;
    end loop;
    return v_result;
end;
$$;

create or replace function "schema".add_primary_key(p_schema text, p_table text, p_constraint text, p_columns text[])
returns void
language plpgsql
as $$
declare v_table_oid oid; v_existing oid; v_actual smallint[]; v_expected smallint[];
begin
    perform "schema"._assert_identifier(p_schema, 'schema'); perform "schema"._assert_identifier(p_table, 'table'); perform "schema"._assert_identifier(p_constraint, 'constraint'); perform "schema"._assert_table(p_schema, p_table); perform "schema"._lock(format('constraint:%I.%I.%I', p_schema, p_table, p_constraint));
    select c.oid into v_table_oid from pg_class c join pg_namespace n on n.oid=c.relnamespace where n.nspname=p_schema and c.relname=p_table;
    v_expected := "schema"._constraint_columns(v_table_oid, p_columns);
    select oid, conkey into v_existing, v_actual from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='p';
    if v_existing is not null then if v_actual <> v_expected then raise exception 'Primary key %.% does not match declared columns', p_schema,p_constraint using errcode='P0001'; end if; perform "schema"._audit('validate_primary_key',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'columns',p_columns)); return; end if;
    execute format('alter table %I.%I add constraint %I primary key (%s)', p_schema,p_table,p_constraint,(select string_agg(format('%I',x),', ') from unnest(p_columns) x));
    if not exists (select 1 from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='p') then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('add_primary_key',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'columns',p_columns));
end;
$$;

create or replace function "schema".add_unique_constraint(p_schema text, p_table text, p_constraint text, p_columns text[])
returns void
language plpgsql
as $$
declare v_table_oid oid; v_existing oid; v_actual smallint[]; v_expected smallint[];
begin
    perform "schema"._assert_identifier(p_schema, 'schema'); perform "schema"._assert_identifier(p_table, 'table'); perform "schema"._assert_identifier(p_constraint, 'constraint'); perform "schema"._assert_table(p_schema, p_table); perform "schema"._lock(format('constraint:%I.%I.%I', p_schema, p_table, p_constraint));
    select c.oid into v_table_oid from pg_class c join pg_namespace n on n.oid=c.relnamespace where n.nspname=p_schema and c.relname=p_table;
    v_expected := "schema"._constraint_columns(v_table_oid, p_columns);
    select oid, conkey into v_existing, v_actual from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='u';
    if v_existing is not null then if v_actual <> v_expected then raise exception 'Unique constraint %.% does not match declared columns',p_schema,p_constraint using errcode='P0001'; end if; perform "schema"._audit('validate_unique_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'columns',p_columns)); return; end if;
    execute format('alter table %I.%I add constraint %I unique (%s)', p_schema,p_table,p_constraint,(select string_agg(format('%I',x),', ') from unnest(p_columns) x));
    if not exists (select 1 from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='u') then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('add_unique_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'columns',p_columns));
end;
$$;

create or replace function "schema".add_foreign_key_not_valid(p_schema text, p_table text, p_constraint text, p_columns text[], p_target_schema text, p_target_table text, p_target_columns text[])
returns void
language plpgsql
as $$
declare v_table_oid oid; v_target_oid oid; v_existing oid; v_actual smallint[]; v_expected smallint[]; v_target_actual smallint[]; v_target_expected smallint[];
begin
    perform "schema"._assert_identifier(p_schema, 'schema'); perform "schema"._assert_identifier(p_table, 'table'); perform "schema"._assert_identifier(p_constraint, 'constraint'); perform "schema"._assert_identifier(p_target_schema, 'target schema'); perform "schema"._assert_identifier(p_target_table, 'target table'); perform "schema"._assert_table(p_schema,p_table); perform "schema"._assert_table(p_target_schema,p_target_table); perform "schema"._lock(format('constraint:%I.%I.%I',p_schema,p_table,p_constraint));
    select c.oid into v_table_oid from pg_class c join pg_namespace n on n.oid=c.relnamespace where n.nspname=p_schema and c.relname=p_table;
    select c.oid into v_target_oid from pg_class c join pg_namespace n on n.oid=c.relnamespace where n.nspname=p_target_schema and c.relname=p_target_table;
    v_expected := "schema"._constraint_columns(v_table_oid,p_columns); v_target_expected := "schema"._constraint_columns(v_target_oid,p_target_columns);
    select oid, conkey, confkey into v_existing, v_actual, v_target_actual from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='f';
    if v_existing is not null then if v_actual <> v_expected or v_target_actual <> v_target_expected or (select confrelid from pg_constraint where oid=v_existing) <> v_target_oid then raise exception 'Foreign key %.% does not match declared source or target',p_schema,p_constraint using errcode='P0001'; end if; perform "schema"._audit('validate_foreign_key',p_schema,p_table,jsonb_build_object('constraint',p_constraint)); return; end if;
    execute format('alter table %I.%I add constraint %I foreign key (%s) references %I.%I (%s) not valid',p_schema,p_table,p_constraint,(select string_agg(format('%I',x),', ') from unnest(p_columns) x),p_target_schema,p_target_table,(select string_agg(format('%I',x),', ') from unnest(p_target_columns) x));
    if not exists (select 1 from pg_constraint where conrelid=v_table_oid and conname=p_constraint and contype='f' and not convalidated) then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('add_foreign_key_not_valid',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'target',format('%I.%I',p_target_schema,p_target_table)));
end;
$$;

create or replace function "schema".validate_constraint(p_schema text, p_table text, p_constraint text)
returns void
language plpgsql
as $$
declare v_oid oid; v_validated boolean;
begin
    perform "schema"._assert_identifier(p_schema,'schema'); perform "schema"._assert_identifier(p_table,'table'); perform "schema"._assert_identifier(p_constraint,'constraint'); perform "schema"._assert_table(p_schema,p_table); perform "schema"._lock(format('constraint:%I.%I.%I',p_schema,p_table,p_constraint));
    select c.oid, c.convalidated into v_oid,v_validated from pg_constraint c join pg_class t on t.oid=c.conrelid join pg_namespace n on n.oid=t.relnamespace where n.nspname=p_schema and t.relname=p_table and c.conname=p_constraint;
    if v_oid is null then raise exception 'Constraint %.% does not exist',p_schema,p_constraint using errcode='42704'; end if;
    if v_validated then perform "schema"._audit('validate_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'already_validated',true)); return; end if;
    execute format('alter table %I.%I validate constraint %I',p_schema,p_table,p_constraint);
    if not (select convalidated from pg_constraint where oid=v_oid) then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('validate_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint));
end;
$$;

create or replace function "schema".add_check_constraint(p_schema text, p_table text, p_constraint text, p_expression text)
returns void
language plpgsql
as $$
declare v_oid oid; v_definition text;
begin
    perform "schema"._assert_identifier(p_schema,'schema'); perform "schema"._assert_identifier(p_table,'table'); perform "schema"._assert_identifier(p_constraint,'constraint'); perform "schema"._assert_expression(p_expression,'check expression'); perform "schema"._assert_table(p_schema,p_table); perform "schema"._lock(format('constraint:%I.%I.%I',p_schema,p_table,p_constraint));
    select c.oid, pg_get_constraintdef(c.oid,true) into v_oid,v_definition from pg_constraint c join pg_class t on t.oid=c.conrelid join pg_namespace n on n.oid=t.relnamespace where n.nspname=p_schema and t.relname=p_table and c.conname=p_constraint and c.contype='c';
    if v_oid is not null then if regexp_replace(lower(v_definition),'\s+','','g') <> regexp_replace(lower('CHECK ('||p_expression||')'),'\s+','','g') then raise exception 'Check constraint %.% exists with a different definition',p_schema,p_constraint using errcode='P0001'; end if; perform "schema"._audit('validate_check_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint)); return; end if;
    execute format('alter table %I.%I add constraint %I check (%s)',p_schema,p_table,p_constraint,p_expression);
    if not exists (select 1 from pg_constraint c join pg_class t on t.oid=c.conrelid join pg_namespace n on n.oid=t.relnamespace where n.nspname=p_schema and t.relname=p_table and c.conname=p_constraint and c.contype='c') then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('add_check_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'expression',p_expression));
end;
$$;

create or replace function "schema".drop_constraint(p_schema text, p_table text, p_constraint text, p_expected_type "char" default null)
returns void
language plpgsql
as $$
declare v_oid oid; v_type "char";
begin
    perform "schema"._assert_identifier(p_schema,'schema'); perform "schema"._assert_identifier(p_table,'table'); perform "schema"._assert_identifier(p_constraint,'constraint'); perform "schema"._assert_table(p_schema,p_table); perform "schema"._lock(format('constraint:%I.%I.%I',p_schema,p_table,p_constraint));
    select c.oid,c.contype into v_oid,v_type from pg_constraint c join pg_class t on t.oid=c.conrelid join pg_namespace n on n.oid=t.relnamespace where n.nspname=p_schema and t.relname=p_table and c.conname=p_constraint;
    if v_oid is null then raise exception 'Constraint %.% does not exist; refusing destructive drift',p_schema,p_constraint using errcode='42704'; end if;
    if p_expected_type is not null and v_type <> p_expected_type then raise exception 'Constraint %.% has type %, expected %',p_schema,p_constraint,v_type,p_expected_type using errcode='P0001'; end if;
    execute format('alter table %I.%I drop constraint %I',p_schema,p_table,p_constraint);
    if exists (select 1 from pg_constraint c join pg_class t on t.oid=c.conrelid join pg_namespace n on n.oid=t.relnamespace where n.nspname=p_schema and t.relname=p_table and c.conname=p_constraint) then raise exception 'Post-DDL verification failed for %.%',p_schema,p_constraint; end if;
    perform "schema"._audit('drop_constraint',p_schema,p_table,jsonb_build_object('constraint',p_constraint,'expected_type',p_expected_type));
end;
$$;
