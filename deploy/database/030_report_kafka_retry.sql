-- Switch CSV recovery from a periodic table scan to durable Kafka delivery.
alter table report_exports add column if not exists run_id uuid;
alter table report_exports add column if not exists delivery_sequence integer not null default 0;

-- Cutover only: enqueue legacy unfinished tasks once, including those whose
-- original Kafka offset was already committed by the previous worker.
with upgraded as (
    update report_exports set run_id=task_id where run_id is null returning task_id,run_id
), deliveries as (
    select gen_random_uuid() as event_id,u.task_id,u.run_id,now() as occurred_at
    from upgraded u join async_tasks t on t.id=u.task_id
    where not t.is_deleted and t.status in (1,2)
)
insert into outbox_messages(id,topic,message_key,payload_json,occurred_at,created_at)
select event_id,'report.export.requested',task_id::text,
    jsonb_build_object('eventId',event_id,'taskId',task_id,'runId',run_id,'sequence',0,
        'occurredAt',occurred_at,'correlationId',event_id::text,
        'eventType','ReportExportDeliveryEvent','schemaVersion',1)::text,
    occurred_at,occurred_at from deliveries;

alter table report_exports alter column run_id set not null;
