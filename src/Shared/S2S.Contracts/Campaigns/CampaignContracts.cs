using S2S.SharedKernel.Enums;
using S2S.Contracts.Common;

namespace S2S.Contracts.Campaigns;

public sealed record CreateCampaignRequest(
    string Name,
    string LandingUrl,
    DateOnly StartDate,
    DateOnly? EndDate,
    CommissionType CommissionType,
    decimal CommissionValue);

// Thông tin chung và hoa hồng dùng lệnh riêng vì thay đổi chính sách tiền cần quyền riêng.
public sealed record UpdateCampaignRequest(
    string Name,
    string LandingUrl,
    DateOnly StartDate,
    DateOnly? EndDate) : VersionedRequest;

public sealed record CampaignView(
    Guid Id,
    Guid AdvertiserId,
    string CampaignCode,
    string Name,
    string LandingUrl,
    CampaignStatus Status,
    CommissionType CommissionType,
    decimal CommissionValue,
    DateOnly StartDate,
    DateOnly? EndDate) : VersionedView
{
    public CampaignParticipationMode ParticipationMode { get; init; } = CampaignParticipationMode.Open;
    public int TermsVersion { get; init; } = 1;
}

public sealed record UpdateCommissionRequest(
    CommissionType CommissionType,
    decimal CommissionValue) : VersionedRequest;

public sealed record CommissionView(
    Guid CampaignId,
    CommissionType CommissionType,
    decimal CommissionValue,
    DateTime UpdatedAt);

public sealed record RotatePostbackCredentialResponse(
    Guid CampaignId,
    string CampaignCode,
    string ApiKey,
    string Secret,
    DateTime RotatedAt);
