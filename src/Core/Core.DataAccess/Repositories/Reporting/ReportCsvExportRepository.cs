using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Events;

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
    public Guid RunId { get; set; }
    public int DeliverySequence { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime DbNow { get; set; }
    public string? ObjectKey { get; set; }
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

// Nếu RetryAt còn ở tương lai, giữ bản ghi Kafka chưa xác nhận offset và tạm dừng phân vùng.
public sealed record ReportExportClaim(ReportExportJob? Job = null, DateTime? RetryAt = null);

public sealed class ReportCsvExportRepository(IDbExecutor db, IUnitOfWorkFactory transactions, IOutboxMessageRepository outbox)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Select = "select t.*,e.owner_role,e.as_of,e.run_id,e.delivery_sequence,e.lease_token,e.lease_until,e.next_attempt_at,e.object_key,e.content_type,e.size_bytes,e.expires_at,now() as db_now from async_tasks t join report_exports e on e.task_id=t.id";
    // Đọc tác vụ xuất báo cáo cùng tiến độ và metadata tệp.
    public Task<ReportExportJob?> GetAsync(Guid id, CancellationToken ct = default) => db.QuerySingleAsync<ReportExportJob>(Select.Replace("join report_exports", "left join report_exports") + " where t.id=@id and not t.is_deleted", new { id }, cancellationToken: ct);

    // Lưu vai trò chủ sở hữu và mốc thời gian của tác vụ xuất.
    public Task AddMetadataAsync(Guid id, string role, DateTime asOf, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("insert into report_exports(task_id,owner_role,as_of,run_id) values(@id,@role,@asOf,@id)", new { id, role, asOf }, tx, ct);

    // Hàm hỗ trợ xử lý trực tiếp. Khi chạy qua Kafka, lấy định danh từ bản ghi Kafka thực tế.
    public async Task<ReportExportJob?> ClaimAsync(Guid id, CancellationToken ct = default)
    {
        var current = await GetAsync(id, ct);
        return current is null ? null : (await ClaimDeliveryAsync(new(id, current.RunId, current.DeliverySequence), ct)).Job;
    }

    // Kiểm tra mã lượt chạy, số thứ tự giao nhận và hạn xử lý theo giờ cơ sở dữ liệu.
    public async Task<ReportExportClaim> ClaimDeliveryAsync(ReportExportDeliveryEvent delivery, CancellationToken ct = default)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var job = await db.QuerySingleAsync<ReportExportJob>(Select + " where t.id=@id and not t.is_deleted for update of t,e", new { id = delivery.TaskId }, tx.Transaction, ct);
        if (job?.AsOf is null || job.RunId != (delivery.RunId ?? delivery.TaskId) || job.DeliverySequence != delivery.Sequence || job.Status is not (1 or 2))
            return new();
        if (job.LeaseUntil > job.DbNow) return new(RetryAt: job.LeaseUntil);
        if (job.Attempt >= 3)
        {
            await FailureLockedAsync(job, "export_retry_exhausted", true, tx.Transaction, ct);
            await tx.CommitAsync(ct);
            return new();
        }
        if (job.NextAttemptAt > job.DbNow) return new(RetryAt: job.NextAttemptAt);
        var token = Guid.NewGuid();
        await db.ExecuteCommandAsync("update report_exports set lease_token=@token,lease_until=now()+interval '2 minutes' where task_id=@id", new { id = job.Id, token }, tx.Transaction, ct);
        await db.ExecuteCommandAsync("update async_tasks set status=2,attempt=attempt+1,started_at=coalesce(started_at,now()),heartbeat_at=now(),updated_at=now(),error_message=null where id=@id", new { id = job.Id }, tx.Transaction, ct);
        await tx.CommitAsync(ct);
        job.LeaseToken = token; job.Status = 2; job.Attempt++;
        return new(job);
    }

    public Task<int> HeartbeatAsync(Guid id, Guid token, int progress, CancellationToken ct) => db.ExecuteCommandAsync("""
        with renewed as (update report_exports set lease_until=now()+interval '2 minutes' where task_id=@id and lease_token=@token returning task_id)
        update async_tasks set heartbeat_at=now(),progress_percent=@progress where id in (select task_id from renewed) and status=2
        """, new { id, token, progress = Math.Clamp(progress, 0, 99) }, cancellationToken: ct);

    // Chỉ lease đang sở hữu mới được công bố tệp, ngăn worker chậm ghi đè kết quả.
    public async Task<bool> CompleteAsync(Guid id, Guid token, string key, long size, CancellationToken ct, string contentType = "text/csv; charset=utf-8")
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var changed = await db.ExecuteCommandAsync("update report_exports set object_key=@key,content_type=@contentType,size_bytes=@size,expires_at=now()+interval '24 hours',lease_until=null,lease_token=null where task_id=@id and lease_token=@token", new { id, token, key, size, contentType }, tx.Transaction, ct);
        if (changed == 0) return false;
        await db.ExecuteCommandAsync("update async_tasks set status=3,progress_percent=100,completed_at=now(),heartbeat_at=now(),error_message=null,result_url=null,updated_at=now() where id=@id", new { id }, tx.Transaction, ct);
        await tx.CommitAsync(ct); return true;
    }

    public async Task FailAsync(Guid id, Guid token, string errorCode, CancellationToken ct, bool permanent = false)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var job = await db.QuerySingleAsync<ReportExportJob>(Select + " where t.id=@id and not t.is_deleted for update of t,e", new { id }, tx.Transaction, ct);
        if (job is null || job.LeaseToken != token || job.Status != 2) return;
        await FailureLockedAsync(job, errorCode, permanent || job.Attempt >= 3, tx.Transaction, ct);
        await tx.CommitAsync(ct);
    }

    private async Task FailureLockedAsync(ReportExportJob job, string errorCode, bool terminal, IDbTransaction tx, CancellationToken ct)
    {
        var next = job.DbNow.AddSeconds(job.Attempt <= 1 ? 10 : 30);
        var sequence = terminal ? job.DeliverySequence : job.DeliverySequence + 1;
        await db.ExecuteCommandAsync("update report_exports set lease_until=null,lease_token=null,delivery_sequence=@sequence,next_attempt_at=@next where task_id=@id", new { id = job.Id, sequence, next }, tx, ct);
        await db.ExecuteCommandAsync("update async_tasks set status=@status,error_message=@errorCode,heartbeat_at=now(),updated_at=now() where id=@id", new { id = job.Id, status = terminal ? 4 : 1, errorCode }, tx, ct);
        IntegrationEvent message = terminal
            ? new ReportExportDeadLetterEvent(job.Id, job.RunId, sequence, job.Attempt, errorCode)
            : new ReportExportDeliveryEvent(job.Id, job.RunId, sequence, next);
        await PublishAsync(job.Id, terminal ? KafkaTopics.ReportExportDeadLetter : KafkaTopics.ReportExportRetry, message, tx, ct);
    }

    // Đổi run ID và ghi outbox cùng giao dịch để lượt retry có danh tính phát tin mới.
    public async Task<int> RetryAsync(Guid id, Guid owner, CancellationToken ct)
    {
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        var job = await db.QuerySingleAsync<ReportExportJob>(Select + " where t.id=@id and not t.is_deleted for update of t,e", new { id }, tx.Transaction, ct);
        if (job is null || job.CreatedBy != owner || job.Status != 4) return 0;
        var runId = Guid.NewGuid();
        await db.ExecuteCommandAsync("update async_tasks set status=1,attempt=0,error_message=null,progress_percent=0,started_at=null,heartbeat_at=null,completed_at=null,updated_at=now() where id=@id", new { id }, tx.Transaction, ct);
        await db.ExecuteCommandAsync("update report_exports set run_id=@runId,delivery_sequence=0,next_attempt_at=now(),lease_token=null,lease_until=null where task_id=@id", new { id, runId }, tx.Transaction, ct);
        await PublishAsync(id, KafkaTopics.ReportExportRequested, new ReportExportDeliveryEvent(id, runId), tx.Transaction, ct);
        await tx.CommitAsync(ct);
        return 1;
    }

    private Task PublishAsync(Guid id, string topic, IntegrationEvent message, IDbTransaction tx, CancellationToken ct) =>
        outbox.AddAsync(new OutboxMessageEntity { Id = message.EventId, Topic = topic, MessageKey = id.ToString(),
            PayloadJson = JsonSerializer.Serialize(message, message.GetType(), Json), OccurredAt = message.OccurredAt,
            CreatedAt = message.OccurredAt }, tx, ct);

    public Task DeadLetterInvalidAsync(string source, string payloadHash, CancellationToken ct)
    {
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("report-export-invalid:" + source)).AsSpan(0, 16));
        var message = new ReportExportInvalidDeliveryEvent(source, payloadHash, "export_invalid_envelope") { EventId = id };
        return db.ExecuteCommandAsync("""
            insert into outbox_messages(id,topic,message_key,payload_json,occurred_at,created_at)
            values(@id,@topic,@key,@payload,@now,@now) on conflict(id) do nothing
            """, new { id, topic = KafkaTopics.ReportExportDeadLetter, key = source,
                payload = JsonSerializer.Serialize(message, Json), now = message.OccurredAt }, cancellationToken: ct);
    }
}
