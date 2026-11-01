using System.Data;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class ReportExportJob
{
    public Guid Id { get; set; }
    public Guid? CreatedBy { get; set; }
    public string TaskType { get; set; } = "";
    public int Status { get; set; }
    public string? PayloadJson { get; set; }
    public string? ErrorMessage { get; set; }
    public int Attempt { get; set; }
    public int ProgressPercent { get; set; }
    public string? OwnerRole { get; set; }
    public DateTime? AsOf { get; set; }
    public Guid? LeaseToken { get; set; }
    public string? ObjectKey { get; set; }
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public sealed class ReportCsvExportRepository(IDbExecutor db, IUnitOfWorkFactory transactions)
{
    private const string Select = "select t.*, e.owner_role,e.as_of,e.lease_token,e.object_key,e.content_type,e.size_bytes,e.expires_at from async_tasks t left join report_exports e on e.task_id=t.id";
    public Task<ReportExportJob?> GetAsync(Guid id, CancellationToken ct = default) => db.QuerySingleAsync<ReportExportJob>(Select + " where t.id=@id and t.is_deleted=false", new { id }, cancellationToken: ct);

    public Task AddMetadataAsync(Guid id, string role, DateTime asOf, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("insert into report_exports(task_id,owner_role,as_of) values(@id,@role,@asOf)", new { id, role, asOf }, tx, ct);

    public async Task<ReportExportJob?> ClaimAsync(Guid id, CancellationToken ct = default)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var job = await db.QuerySingleAsync<ReportExportJob>(Select.Replace("left join", "join") + " where t.id=@id and t.is_deleted=false for update of t,e", new { id }, tx.Transaction, ct);
        if (job?.AsOf is null) return null;
        var token = Guid.NewGuid();
        var changed = await db.ExecuteCommandAsync("""
            update report_exports e set lease_token=@token,lease_until=now()+interval '2 minutes'
            from async_tasks t where e.task_id=t.id and t.id=@id and t.attempt<3 and t.status in (1,2)
            and e.next_attempt_at<=now() and (e.lease_until is null or e.lease_until<now())
            """, new { id, token }, tx.Transaction, ct);
        if (changed == 0) return null;
        await db.ExecuteCommandAsync("update async_tasks set status=2,attempt=attempt+1,started_at=coalesce(started_at,now()),heartbeat_at=now(),updated_at=now(),error_message=null where id=@id", new { id }, tx.Transaction, ct);
        await tx.CommitAsync(ct);
        job.LeaseToken = token; job.Status = 2; job.Attempt++;
        return job;
    }

    public Task<int> HeartbeatAsync(Guid id, Guid token, int progress, CancellationToken ct) => db.ExecuteCommandAsync("""
        with renewed as (update report_exports set lease_until=now()+interval '2 minutes' where task_id=@id and lease_token=@token returning task_id)
        update async_tasks set heartbeat_at=now(),progress_percent=@progress where id in (select task_id from renewed) and status=2
        """, new { id, token, progress = Math.Clamp(progress, 0, 99) }, cancellationToken: ct);

    public async Task<bool> CompleteAsync(Guid id, Guid token, string key, long size, CancellationToken ct)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var changed = await db.ExecuteCommandAsync("update report_exports set object_key=@key,content_type='text/csv; charset=utf-8',size_bytes=@size,expires_at=now()+interval '24 hours',lease_until=null,lease_token=null where task_id=@id and lease_token=@token", new { id, token, key, size }, tx.Transaction, ct);
        if (changed == 0) return false;
        await db.ExecuteCommandAsync("update async_tasks set status=3,progress_percent=100,completed_at=now(),heartbeat_at=now(),error_message=null,result_url=null,updated_at=now() where id=@id", new { id }, tx.Transaction, ct);
        await tx.CommitAsync(ct); return true;
    }

    public async Task FailAsync(Guid id, Guid token, string errorCode, CancellationToken ct)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var changed = await db.ExecuteCommandAsync("update report_exports set lease_until=null,lease_token=null,next_attempt_at=now()+interval '10 seconds' where task_id=@id and lease_token=@token", new { id, token }, tx.Transaction, ct);
        if (changed == 0) return;
        await db.ExecuteCommandAsync("update async_tasks set status=case when attempt>=3 then 4 else 1 end,error_message=@errorCode,updated_at=now(),heartbeat_at=now() where id=@id", new { id, errorCode }, tx.Transaction, ct);
        await tx.CommitAsync(ct);
    }

    public Task<int> RetryAsync(Guid id, Guid owner, CancellationToken ct) => db.ExecuteCommandAsync("""
        with reset as (update async_tasks set status=1,attempt=0,error_message=null,progress_percent=0,completed_at=null,updated_at=now()
          where id=@id and created_by=@owner and status=4 and exists(select 1 from report_exports where task_id=@id) returning id)
        update report_exports set next_attempt_at=now(),lease_token=null,lease_until=null where task_id in (select id from reset)
        """, new { id, owner }, cancellationToken: ct);

    public async Task<IReadOnlyList<Guid>> RecoverableAsync(CancellationToken ct)
    {
        await db.ExecuteCommandAsync("""
            update async_tasks t set status=4,error_message='export_retry_exhausted',updated_at=now()
            from report_exports e where e.task_id=t.id and t.status in (1,2) and t.attempt>=3 and (e.lease_until is null or e.lease_until<now())
            """, cancellationToken: ct);
        return await db.QueryAsync<Guid>("select t.id from async_tasks t join report_exports e on e.task_id=t.id where t.is_deleted=false and t.status in (1,2) and t.attempt<3 and e.next_attempt_at<=now() and (e.lease_until is null or e.lease_until<now()) order by t.created_at limit 20", cancellationToken: ct);
    }
}
