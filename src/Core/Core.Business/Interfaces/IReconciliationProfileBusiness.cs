using S2S.Contracts.Reconciliations;

namespace S2S.Core.Business.Interfaces;

// Cấu hình ánh xạ thuộc phạm vi Advertiser vì các đối tác có định dạng tệp khác nhau.
public interface IReconciliationProfileBusiness
{
    Task<IReadOnlyList<ReconciliationProfileView>> GetAsync(CancellationToken cancellationToken = default);
    Task<Guid> CreateAsync(UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(Guid id, UpsertReconciliationProfileRequest request, CancellationToken cancellationToken = default);
}
