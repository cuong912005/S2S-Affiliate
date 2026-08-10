using S2S.Core.Model.Reconciliations;

namespace S2S.Core.DataAccess.Repositories;

public interface IReconciliationItemRepository : IBaseRepository<ReconciliationItemEntity, Guid>
{
    Task<IReadOnlyList<ReconciliationItemEntity>> GetByReconciliationIdAsync(Guid reconciliationId, CancellationToken cancellationToken = default);
}
