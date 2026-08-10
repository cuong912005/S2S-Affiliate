using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Tracking;

public sealed record CreateTrackingLinkRequest(
    Guid CampaignId,
    string? Source,
    string? SubId);

public sealed record UpdateTrackingLinkRequest(
    string? Source,
    string? SubId,
    TrackingLinkStatus Status);

public sealed record TrackingLinkView(
    Guid Id,
    Guid CampaignId,
    Guid PublisherId,
    string TrackingCode,
    string Url,
    string? Source,
    TrackingLinkStatus Status,
    DateTime CreatedAt);

public sealed record ClickView(
    Guid Id,
    Guid TrackingLinkId,
    string ClickCode,
    string? IpAddress,
    string? UserAgent,
    ClickStatus Status,
    DateTime ClickedAt);
