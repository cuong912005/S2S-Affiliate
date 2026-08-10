using System.Data;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories;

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
}
