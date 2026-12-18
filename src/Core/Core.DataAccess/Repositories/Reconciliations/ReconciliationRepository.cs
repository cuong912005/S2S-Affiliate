using System.Data;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public sealed class ReconciliationRepository : BaseRepository<ReconciliationEntity, Guid>, IReconciliationRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ReconciliationRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<int> ChangeStatusAsync(
        Guid reconciliationId,
        AsyncTaskStatus status,
        string? errorMessage = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations
            set status = @status,
                error_message = @errorMessage,
                updated_at = @updatedAt
            where id = @reconciliationId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { reconciliationId, status, errorMessage, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }

    // Chuyển pha đối soát nếu phiên vẫn ở pha được yêu cầu.
    public Task<int> ChangeStageAsync(Guid reconciliationId, ReconciliationStage expected, ReconciliationStage next, AsyncTaskStatus status, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations set stage=@next, status=@status, current_task_id=@taskId, updated_at=@updatedAt
            where id=@reconciliationId and stage=@expected and is_deleted=false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new { reconciliationId, expected, next, status, taskId, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    // Chỉ worker của đúng task và giai đoạn chờ mới được bắt đầu xử lý.
    public Task<int> StartPhaseAsync(Guid reconciliationId, Guid taskId, ReconciliationStage expected, ReconciliationStage next, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        => _dbExecutor.ExecuteCommandAsync("""
            update reconciliations set stage=@next,status=@running,updated_at=@now
            where id=@reconciliationId and current_task_id=@taskId and stage=@expected and is_deleted=false
            """, new { reconciliationId, taskId, expected, next, running = AsyncTaskStatus.Running, now = DateTime.UtcNow }, transaction, cancellationToken);

    public Task<int> UpdateProgressAsync(Guid reconciliationId, ReconciliationStage stage, int progressPercent, int totalRows, int validRows, int invalidRows, string? errorCode = null, string? errorMessage = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations set stage=@stage, progress_percent=@progressPercent, total_rows=@totalRows,
              valid_rows=@validRows, invalid_rows=@invalidRows, error_code=@errorCode, error_message=@errorMessage,
              status=case when @stage in (10,11) then @failed else status end, updated_at=@updatedAt where id=@reconciliationId
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new { reconciliationId, stage, progressPercent, totalRows, validRows, invalidRows, errorCode, errorMessage, failed = AsyncTaskStatus.Failed, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> CompleteReadAsync(Guid reconciliationId, Guid taskId, int totalRows, int validRows, int invalidRows, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations
            set stage = @stage, status = @status, progress_percent = 100,
                total_rows = @totalRows, valid_rows = @validRows, invalid_rows = @invalidRows,
                error_code = null, error_message = null, updated_at = @updatedAt
            where id = @reconciliationId and current_task_id = @taskId
              and stage in (@reading, @validating) and is_deleted = false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new
        {
            reconciliationId, taskId, totalRows, validRows, invalidRows,
            stage = ReconciliationStage.Validated, status = AsyncTaskStatus.Completed,
            reading = ReconciliationStage.Reading, validating = ReconciliationStage.Validating,
            updatedAt = DateTime.UtcNow
        }, transaction, cancellationToken);
    }

    public Task<int> QueueExportAsync(Guid reconciliationId, Guid taskId, DateTime systemSnapshotAt, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        => _dbExecutor.ExecuteCommandAsync("""
            update reconciliations set stage=@queued,system_snapshot_at=@systemSnapshotAt,progress_percent=80,updated_at=@now
            where id=@reconciliationId and current_task_id=@taskId and stage=@comparing and is_deleted=false
            """, new { reconciliationId, taskId, systemSnapshotAt, queued = ReconciliationStage.ExportQueued,
                comparing = ReconciliationStage.Comparing, now = DateTime.UtcNow }, transaction, cancellationToken);

    public Task<int> AcquireExportAsync(Guid reconciliationId, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        => _dbExecutor.ExecuteCommandAsync("""
            update reconciliations set stage=@exporting,status=@running,updated_at=@now
            where id=@reconciliationId and current_task_id=@taskId and stage=@queued and is_deleted=false
            """, new { reconciliationId, taskId, queued = ReconciliationStage.ExportQueued,
                exporting = ReconciliationStage.Exporting, running = AsyncTaskStatus.Running, now = DateTime.UtcNow }, transaction, cancellationToken);

    // Gắn tệp kết quả với task hiện hành để lượt xuất cũ không hoàn tất phiên đã retry.
    public Task<int> CompleteExportAsync(Guid reconciliationId, Guid taskId, string resultObjectKey, DateTime systemSnapshotAt, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations r
            set stage = @stage, status = @status, progress_percent = 100,
                total_rows = s.total_rows, matched_rows = s.matched_rows,
                mismatched_rows = s.total_rows - s.matched_rows,
                only_in_system_rows = s.only_in_system_rows,
                only_in_advertiser_rows = s.only_in_advertiser_rows,
                result_object_key = @resultObjectKey, system_snapshot_at = @systemSnapshotAt,
                completed_at = @completedAt, error_code = null, error_message = null,
                updated_at = @completedAt
            from (
                select count(*)::integer total_rows,
                       count(*) filter (where outcome = 1)::integer matched_rows,
                       count(*) filter (where outcome = 6)::integer only_in_system_rows,
                       count(*) filter (where outcome = 7)::integer only_in_advertiser_rows
                from reconciliation_items where reconciliation_id = @reconciliationId and is_deleted = false
            ) s
            where r.id = @reconciliationId and r.current_task_id = @taskId
              and r.stage = @comparing and r.is_deleted = false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new
        {
            reconciliationId, taskId, resultObjectKey, systemSnapshotAt,
            stage = ReconciliationStage.Completed, status = AsyncTaskStatus.Completed,
            comparing = ReconciliationStage.Exporting, completedAt = DateTime.UtcNow
        }, transaction, cancellationToken);
    }

    public Task<int> FailPhaseAsync(Guid reconciliationId, Guid taskId, string errorCode, string errorMessage, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations set stage=@stage, status=@status, error_code=@errorCode,
              error_message=@errorMessage, updated_at=@updatedAt
            where id=@reconciliationId and current_task_id=@taskId
              and stage not in (@completed,@failed,@cancelled) and is_deleted=false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new
        {
            reconciliationId, taskId, errorCode, errorMessage = errorMessage.Length > 1000 ? errorMessage[..1000] : errorMessage,
            stage = ReconciliationStage.Failed, status = AsyncTaskStatus.Failed,
            completed = ReconciliationStage.Completed, failed = ReconciliationStage.Failed,
            cancelled = ReconciliationStage.Cancelled, updatedAt = DateTime.UtcNow
        }, transaction, cancellationToken);
    }

    // Thay mã tác vụ và xếp lại pha lỗi của phiên đối soát.
    public Task<int> QueueRetryAsync(Guid reconciliationId, ReconciliationStage expectedStage, ReconciliationStage queuedStage, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations set stage=@queuedStage, status=@status, current_task_id=@taskId,
              progress_percent=0, error_code=null, error_message=null, updated_at=@updatedAt
            where id=@reconciliationId and stage=@expectedStage and is_deleted=false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new { reconciliationId, expectedStage, queuedStage, taskId, status = AsyncTaskStatus.Pending, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    // Đánh dấu hủy khi phiên đang ở pha cho phép.
    public Task<int> CancelAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update reconciliations set stage=@cancelled, status=@status, updated_at=@updatedAt
            where id=@reconciliationId and stage in (@uploadPending,@uploaded,@validated,@failed,@readQueued,@compareQueued) and is_deleted=false
            """;
        return _dbExecutor.ExecuteCommandAsync(sql, new
        {
            reconciliationId, cancelled = ReconciliationStage.Cancelled, status = AsyncTaskStatus.Cancelled,
            uploadPending = ReconciliationStage.UploadPending, uploaded = ReconciliationStage.Uploaded,
            validated = ReconciliationStage.Validated, failed = ReconciliationStage.Failed,
            readQueued = ReconciliationStage.ReadQueued, compareQueued = ReconciliationStage.CompareQueued,
            updatedAt = DateTime.UtcNow
        }, transaction, cancellationToken);
    }

    public Task<IReadOnlyList<ReconciliationArtifact>> GetExpiredArtifactsAsync(DateTime cutoff, int limit, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select id reconciliation_id, input_object_key, result_object_key
            from reconciliations
            where is_deleted=false and created_at < @cutoff
              and stage in (@completed,@failed,@cancelled)
              and (input_object_key is not null or result_object_key is not null)
            order by created_at
            limit @limit
            """;
        return _dbExecutor.QueryAsync<ReconciliationArtifact>(sql, new
        {
            cutoff, limit = Math.Clamp(limit, 1, 1_000), completed = ReconciliationStage.Completed,
            failed = ReconciliationStage.Failed, cancelled = ReconciliationStage.Cancelled
        }, cancellationToken: cancellationToken);
    }

    public Task<int> ClearArtifactKeysAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        => _dbExecutor.ExecuteCommandAsync(
            "update reconciliations set input_object_key=null,result_object_key=null,updated_at=@updatedAt where id=@reconciliationId and is_deleted=false",
            new { reconciliationId, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);

    public Task<IReadOnlyList<StuckReconciliation>> GetStuckAsync(DateTime heartbeatCutoff, int limit, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select r.id reconciliation_id, r.current_task_id task_id
            from reconciliations r
            join async_tasks t on t.id=r.current_task_id
            where r.is_deleted=false and r.stage in (@reading,@validating,@comparing,@exportQueued,@exporting)
              and t.status=@running and coalesce(t.heartbeat_at,t.started_at,t.created_at) < @heartbeatCutoff
            order by coalesce(t.heartbeat_at,t.started_at,t.created_at)
            limit @limit
            """;
        return _dbExecutor.QueryAsync<StuckReconciliation>(sql, new
        {
            heartbeatCutoff, limit = Math.Clamp(limit, 1, 200), reading = ReconciliationStage.Reading,
            validating = ReconciliationStage.Validating, comparing = ReconciliationStage.Comparing,
            exportQueued = ReconciliationStage.ExportQueued, exporting = ReconciliationStage.Exporting,
            running = AsyncTaskStatus.Running
        }, cancellationToken: cancellationToken);
    }

    // Lấy dữ liệu phân trang phiên đối soát của nhà quảng cáo.
    public async Task<PagedResult<ReconciliationEntity>> GetPagedForAdvertiserAsync(Guid advertiserId, QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var pageSize = Math.Clamp(filter.PageSize, 1, 200); var pageIndex = Math.Max(1, filter.PageIndex); var offset = (pageIndex - 1) * pageSize;
        var campaignText = filter.Conditions.FirstOrDefault(x => x.Field.Equals("campaignId", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        Guid? campaignId = Guid.TryParse(campaignText, out var parsedCampaign) ? parsedCampaign : null;
        var statusText = filter.Conditions.FirstOrDefault(x => x.Field.Equals("status", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        int? status = Enum.TryParse<AsyncTaskStatus>(statusText, true, out var parsedStatus) ? (int)parsedStatus : int.TryParse(statusText, out var numericStatus) ? numericStatus : null;
        const string where = "advertiser_id=@advertiserId and is_deleted=false and (cast(@campaignId as uuid) is null or campaign_id=@campaignId) and (cast(@status as integer) is null or status=@status) and (cast(@search as text) is null or id::text ilike @search or file_name ilike @search)";
        var parameters = new { advertiserId, campaignId, status, search = string.IsNullOrWhiteSpace(filter.Search) ? null : $"%{filter.Search.Trim()}%", offset, pageSize };
        var items = await _dbExecutor.QueryAsync<ReconciliationEntity>($"select * from reconciliations where {where} order by created_at desc offset @offset limit @pageSize", parameters, cancellationToken: cancellationToken);
        var total = await _dbExecutor.QuerySingleAsync<long>($"select count(1) from reconciliations where {where}", parameters, cancellationToken: cancellationToken);
        return new PagedResult<ReconciliationEntity>(items, pageIndex, pageSize, total);
    }
}
