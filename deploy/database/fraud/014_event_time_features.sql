-- Immutable pre-inference inputs: retries and replay must not observe newer history.
alter table fraud_raw_events
    add column if not exists currency varchar(10),
    add column if not exists signature_valid boolean;

-- Only backfill fields actually present in the historical payload. Missing stays unknown.
update fraud_raw_events
set currency = upper(left(coalesce(payload_json::jsonb ->> 'currency',
                                  payload_json::jsonb -> 'metadata' ->> 'currency'), 10)),
    signature_valid = case lower(coalesce(payload_json::jsonb ->> 'signatureValid',
                                         payload_json::jsonb -> 'metadata' ->> 'signatureValid'))
        when 'true' then true when '1' then true when 'false' then false when '0' then false end
where currency is null and signature_valid is null;

create table if not exists fraud_event_feature_inputs
(
    -- Inputs have their own retention, independent of raw payload retention.
    event_id uuid primary key,
    semantics_version varchar(100) not null,
    event_time timestamp with time zone not null,
    observed_before timestamp with time zone not null,
    request_json text not null,
    input_sha256 char(64) not null,
    output_event_json text,
    created_at timestamp with time zone not null default now()
);

create index if not exists idx_fraud_raw_event_time_received
    on fraud_raw_events(occurred_at, received_at);

-- Refuse silent overwrite of a frozen feature input, including accidental replay updates.
create or replace function preserve_fraud_feature_input() returns trigger language plpgsql as $$
begin
    if (new.event_id, new.semantics_version, new.event_time, new.observed_before,
        new.request_json, new.input_sha256) is distinct from
       (old.event_id, old.semantics_version, old.event_time, old.observed_before,
        old.request_json, old.input_sha256) then
        raise exception 'fraud feature input is immutable';
    end if;
    if old.output_event_json is not null and new.output_event_json is distinct from old.output_event_json then
        raise exception 'fraud output event is immutable';
    end if;
    return new;
end $$;
drop trigger if exists preserve_fraud_feature_input on fraud_event_feature_inputs;
create trigger preserve_fraud_feature_input before update on fraud_event_feature_inputs
    for each row execute function preserve_fraud_feature_input();
