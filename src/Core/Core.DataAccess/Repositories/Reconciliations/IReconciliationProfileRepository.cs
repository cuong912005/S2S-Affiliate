using S2S.Core.Model.Reconciliations;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public interface IReconciliationProfileRepository : IBaseRepository<ReconciliationProfileEntity, Guid>
{
    Task<ReconciliationProfileEntity?> GetActiveForAdvertiserAsync(Guid profileId, Guid advertiserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReconciliationProfileEntity>> GetActiveListAsync(Guid? advertiserId, CancellationToken cancellationToken = default);
    Task<Guid> InsertProfileAsync(ReconciliationProfileEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task UpdateProfileAsync(ReconciliationProfileEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
