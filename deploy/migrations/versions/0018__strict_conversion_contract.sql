-- This version intentionally uses the strict toolkit. It is a contract check for
-- columns introduced by the legacy baseline; drift is a hard failure.
select "schema".add_column('public', 'conversions', 'refunded_amount', 'numeric(18,2)', false, '0');
select "schema".add_column('public', 'conversions', 'last_change_reason', 'varchar(500)', true, null);
