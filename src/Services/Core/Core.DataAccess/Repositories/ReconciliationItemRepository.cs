using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories;

public sealed class ReconciliationItemRepository : BaseRepository<ReconciliationItemEntity, Guid>, IReconciliationItemRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ReconciliationItemRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<IReadOnlyList<ReconciliationItemEntity>> GetByReconciliationIdAsync(Guid reconciliationId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from reconciliation_items
            where reconciliation_id = @reconciliationId
              and is_deleted = false
            order by created_at asc
            """;

        return _dbExecutor.QueryAsync<ReconciliationItemEntity>(sql, new { reconciliationId }, cancellationToken: cancellationToken);
    }
}
