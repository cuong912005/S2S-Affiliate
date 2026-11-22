using S2S.SharedKernel.Enums;
using S2S.Contracts.Common;

namespace S2S.Contracts.Tracking;

// Không nhận Publisher ID khi tạo link để nguồn ghi nhận luôn thuộc người đăng nhập.
public sealed record CreateTrackingLinkRequest(
    Guid CampaignId,
    string? Source,
    string? SubId);

public sealed record UpdateTrackingLinkRequest(
    string? Source,
    string? SubId,
    TrackingLinkStatus Status) : VersionedRequest;

public sealed record TrackingLinkView(
    Guid Id,
    Guid CampaignId,
    Guid PublisherId,
    string TrackingCode,
    string Url,
    string? Source,
    TrackingLinkStatus Status,
    DateTime CreatedAt,
    string? SubId = null) : VersionedView;

public sealed record ClickView(
    Guid Id,
    Guid TrackingLinkId,
    string ClickCode,
    string? IpAddress,
    string? UserAgent,
    ClickStatus Status,
    DateTime ClickedAt);
