using S2S.Contracts.Campaigns;
using S2S.Core.Model.Campaigns;

namespace S2S.Core.Business.Interfaces;

// Tách lệnh đổi trạng thái chiến dịch vì mỗi bước có điều kiện nghiệp vụ riêng.
public interface ICampaignBusiness : IBaseBusiness<CampaignEntity, Guid, CreateCampaignRequest, UpdateCampaignRequest, CampaignView>
{
    Task ActivateAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default);

    Task PauseAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default);

    Task EndAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default);

    Task<CommissionView> UpdateCommissionAsync(Guid campaignId, UpdateCommissionRequest request, CancellationToken cancellationToken = default);

    Task<RotatePostbackCredentialResponse> RotatePostbackCredentialAsync(Guid campaignId, string? rowVersion, CancellationToken cancellationToken = default);
}
