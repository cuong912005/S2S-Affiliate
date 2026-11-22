using S2S.Core.Model.Reconciliations;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

// Thay toàn bộ kết quả trong một giao dịch để màn hình không đọc tập đối soát dở dang.
public interface IReconciliationItemRepository : IBaseRepository<ReconciliationItemEntity, Guid>
{
    Task<IReadOnlyList<ReconciliationItemEntity>> GetByReconciliationIdAsync(Guid reconciliationId, CancellationToken cancellationToken = default);
    Task<PagedResult<ReconciliationItemEntity>> GetPagedAsync(Guid reconciliationId, QueryFilter filter, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, int>> GetOutcomeCountsAsync(Guid reconciliationId, CancellationToken cancellationToken = default);
    Task ReplaceComparisonResultsAsync(Guid reconciliationId, IDbTransaction transaction, CancellationToken cancellationToken = default);
}
