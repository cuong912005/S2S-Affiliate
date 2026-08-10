using System.Data;
using S2S.Core.Model.Reconciliations;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories;

public interface IReconciliationRepository : IBaseRepository<ReconciliationEntity, Guid>
{
    Task<int> ChangeStatusAsync(
        Guid reconciliationId,
        AsyncTaskStatus status,
        string? errorMessage = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
