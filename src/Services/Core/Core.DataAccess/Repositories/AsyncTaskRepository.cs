using S2S.Core.Model.Tasks;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories;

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
}
