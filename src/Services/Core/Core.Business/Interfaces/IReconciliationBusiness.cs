using S2S.Contracts.Reconciliations;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

public interface IReconciliationBusiness
{
    Task<ReconciliationView?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<ReconciliationView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<Guid> CreateAsync(CreateReconciliationRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReconciliationItemView>> GetItemsAsync(Guid id, CancellationToken cancellationToken = default);

    Task ApplyAsync(Guid id, CancellationToken cancellationToken = default);
}
