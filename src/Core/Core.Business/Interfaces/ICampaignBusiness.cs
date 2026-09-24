using S2S.Contracts.Campaigns;
using S2S.Core.Model.Campaigns;

namespace S2S.Core.Business.Interfaces;

public interface ICampaignBusiness : IBaseBusiness<CampaignEntity, Guid, CreateCampaignRequest, UpdateCampaignRequest, CampaignView>
{
    Task ActivateAsync(Guid campaignId, CancellationToken cancellationToken = default);

    Task PauseAsync(Guid campaignId, CancellationToken cancellationToken = default);

    Task EndAsync(Guid campaignId, CancellationToken cancellationToken = default);

    Task<CommissionView> UpdateCommissionAsync(Guid campaignId, UpdateCommissionRequest request, CancellationToken cancellationToken = default);

    Task<RotatePostbackCredentialResponse> RotatePostbackCredentialAsync(Guid campaignId, CancellationToken cancellationToken = default);
}
