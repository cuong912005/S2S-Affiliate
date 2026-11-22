-- Queue existing CSV-only reconciliation results for the dedicated export worker.
-- Persist the new task, stage and Kafka delivery in the same migration transaction.
with legacy as (
    select id, gen_random_uuid() task_id, created_by, advertiser_id
    from reconciliations
    where not is_deleted and stage = 9 and result_object_key is not null
      and (current_task_id is null
           or result_object_key not like '%/' || replace(current_task_id::text, '-', '') || '/result.csv')
), tasks as (
    insert into async_tasks(id, task_type, aggregate_id, owner_id, status, payload_json, created_at, created_by)
    select task_id, 'ReconciliationExport', id, coalesce(advertiser_id, created_by), 1,
           json_build_object('id', id)::text, now(), created_by from legacy
    returning id, aggregate_id
), queued as (
    update reconciliations r
    set stage = 12, status = 1, current_task_id = t.id, progress_percent = 80,
        system_snapshot_at = coalesce(r.system_snapshot_at, r.completed_at, r.created_at),
        error_code = null, error_message = null, updated_at = now()
    from tasks t where r.id = t.aggregate_id
    returning r.id, t.id task_id
)
insert into outbox_messages(id, topic, message_key, payload_json, occurred_at, created_at)
select gen_random_uuid(), 'reconciliation.export.requested', id::text,
       json_build_object('reconciliationId', id, 'taskId', task_id)::text, now(), now()
from queued;
