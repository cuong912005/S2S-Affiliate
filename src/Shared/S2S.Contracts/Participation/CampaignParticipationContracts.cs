using S2S.Contracts.Common;
using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Participation;

// Phiên bản điều khoản chứng minh Publisher chấp nhận đúng nội dung đang có hiệu lực.
public sealed record SubmitCampaignApplicationRequest(string ChannelUrl, string TrafficType, int TermsVersion, string IdempotencyKey);
public sealed record JoinCampaignRequest(int TermsVersion, string IdempotencyKey);
public sealed record ParticipationCommandRequest(string? Reason, string IdempotencyKey) : VersionedRequest;
public sealed record ConfigureParticipationRequest(CampaignParticipationMode ParticipationMode, string TermsContent, string IdempotencyKey) : VersionedRequest;
public sealed record ParticipationSearchRequest(Guid? CampaignId = null, int PageIndex = 1, int PageSize = 20, string? Status = null);
public sealed record CampaignTermsView(Guid CampaignId, int Version, string Content);
public sealed record CampaignApplicationView(Guid Id, Guid CampaignId, Guid PublisherId, string ChannelUrl, string TrafficType,
    int TermsVersion, CampaignApplicationStatus Status, DateTime SubmittedAt, Guid? ReviewedBy, DateTime? ReviewedAt, string? Reason) : VersionedView;
public sealed record CampaignMembershipView(Guid Id, Guid CampaignId, Guid PublisherId, CampaignMembershipStatus Status,
    string Origin, int TermsVersion, string? Reason, DateTime CreatedAt) : VersionedView;
public sealed record CampaignParticipationView(Guid CampaignId, CampaignParticipationMode ParticipationMode,
    int TermsVersion, string TermsContent, CampaignApplicationView? Application, CampaignMembershipView? Membership) : VersionedView;
