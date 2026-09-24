using S2S.Contracts.Reconciliations;

namespace S2S.Core.Business.Interfaces;

public interface IReconciliationProfileBusiness
{
    Task<IReadOnlyList<ReconciliationProfileView>> GetAsync(CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(Guid id, UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default);
}
