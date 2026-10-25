-- Keep existing migration checksums unchanged. Install this compatibility fix
-- before 0018: PostgreSQL formats varchar(n) as character varying(n).
-- Preserve length, nullability and default checks in the strict toolkit.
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
    select regexp_replace(format_type(a.atttypid, a.atttypmod), '^character varying', 'varchar'),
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
