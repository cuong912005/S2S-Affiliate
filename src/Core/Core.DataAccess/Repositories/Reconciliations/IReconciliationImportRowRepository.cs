using S2S.Core.Model.Reconciliations;
using System.Data;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
namespace S2S.Core.DataAccess.Repositories.Reconciliations;
public interface IReconciliationImportRowRepository : IBaseRepository<ReconciliationImportRowEntity, Guid>
{
    Task InsertBatchAsync(Guid reconciliationId, IReadOnlyList<ReconciliationImportRowEntity> rows, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<PagedResult<ReconciliationImportRowEntity>> GetPagedAsync(Guid reconciliationId, QueryFilter filter, CancellationToken cancellationToken = default);
    Task DeleteByReconciliationIdAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
