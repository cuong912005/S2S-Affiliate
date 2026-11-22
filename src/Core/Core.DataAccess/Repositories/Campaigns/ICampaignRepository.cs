using System.Data;
using S2S.Core.Model.Campaigns;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Campaigns;

// Danh mục Publisher có phạm vi công khai riêng với danh sách chiến dịch do Advertiser sở hữu.
public interface ICampaignRepository : IBaseRepository<CampaignEntity, Guid>
{
    Task<S2S.SharedKernel.Results.PagedResult<CampaignEntity>> GetPublisherCatalogAsync(S2S.SharedKernel.Filtering.QueryFilter filter, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CampaignEntity>> GetActiveByAdvertiserAsync(Guid advertiserId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CampaignEntity>> GetByAdvertiserAsync(Guid advertiserId, CancellationToken cancellationToken = default);

    Task<CampaignEntity?> GetByCampaignCodeAsync(string campaignCode, CancellationToken cancellationToken = default);

    Task<int> ChangeStatusAsync(Guid campaignId, CampaignStatus status, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> UpdateCommissionAsync(
        Guid campaignId,
        CommissionType commissionType,
        decimal commissionValue,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<int> UpdatePostbackCredentialAsync(
        Guid campaignId,
        string apiKeyHash,
        string secret,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
