using S2S.Core.Model.Tasks;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class AsyncTaskRepository : BaseRepository<AsyncTaskEntity, Guid>, IAsyncTaskRepository
{
    private readonly IDbExecutor _dbExecutor;

    public AsyncTaskRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<int> ChangeStatusAsync(
        Guid taskId,
        AsyncTaskStatus status,
        string? resultUrl,
        string? errorMessage,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update async_tasks
            set status = @status,
                result_url = @resultUrl,
                error_message = @errorMessage,
                updated_at = @updatedAt
            where id = @taskId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { taskId, status, resultUrl, errorMessage, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }

    public Task<int> StartAsync(Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = "update async_tasks set status=@status, started_at=coalesce(started_at,@now), heartbeat_at=@now, attempt=attempt+1, updated_at=@now where id=@taskId and status in (@pending,@running)";
        return _dbExecutor.ExecuteCommandAsync(sql, new { taskId, status = AsyncTaskStatus.Running, pending = AsyncTaskStatus.Pending, running = AsyncTaskStatus.Running, now = DateTime.UtcNow }, transaction, cancellationToken);
    }

    // Chỉ gia hạn task đang chạy để không vô tình hồi sinh tác vụ đã kết thúc.
    public Task<int> HeartbeatAsync(Guid taskId, int progressPercent, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = "update async_tasks set progress_percent=@progressPercent,heartbeat_at=@now,updated_at=@now where id=@taskId and status=@running";
        return _dbExecutor.ExecuteCommandAsync(sql, new { taskId, progressPercent = Math.Clamp(progressPercent, 0, 99), running = AsyncTaskStatus.Running, now = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> CompleteAsync(Guid taskId, int progressPercent = 100, string? resultUrl = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = "update async_tasks set status=@status, progress_percent=@progressPercent, result_url=@resultUrl, completed_at=@now, heartbeat_at=@now, error_message=null, updated_at=@now where id=@taskId";
        return _dbExecutor.ExecuteCommandAsync(sql, new { taskId, status = AsyncTaskStatus.Completed, progressPercent, resultUrl, now = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> FailAsync(Guid taskId, string errorMessage, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = "update async_tasks set status=@status, error_message=@errorMessage, completed_at=@now, heartbeat_at=@now, updated_at=@now where id=@taskId";
        return _dbExecutor.ExecuteCommandAsync(sql, new { taskId, status = AsyncTaskStatus.Failed, errorMessage = errorMessage.Length > 1000 ? errorMessage[..1000] : errorMessage, now = DateTime.UtcNow }, transaction, cancellationToken);
    }
}
