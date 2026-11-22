namespace S2S.Contracts.Disputes;

public sealed record CreateDisputeRequest(Guid CampaignId, Guid? ConversionId, string? OrderReference,
    string Reason, string Message, string IdempotencyKey);
public sealed record DisputeSearchRequest(string? Status = null, Guid? ConversionId = null, int PageIndex = 1, int PageSize = 30);
// Kết hợp phiên bản và khóa chống lặp để vừa phát hiện dữ liệu cũ vừa hỗ trợ retry quyết định.
public sealed record DisputeActionRequest(string RowVersion, string IdempotencyKey, string? Message = null,
    Guid? AssigneeId = null, string? Resolution = null, string? ExpectedConversionVersion = null);
public sealed record DisputeMessageRequest(string RowVersion, string IdempotencyKey, string Body, string Visibility = "Public");
public sealed record DisputeView(Guid Id, Guid CampaignId, Guid PublisherId, Guid AdvertiserId, Guid? ConversionId,
    string Kind, string? OrderReference, string Reason, string Status, Guid? AssigneeId, bool HoldActive,
    DateTime ResponseDueAt, string DeadlineTimezone, string? Resolution, string? ResolutionApplicationStatus,
    DateTime CreatedAt, DateTime UpdatedAt, string RowVersion);
public sealed record DisputeMessageView(Guid Id, Guid AuthorId, string Visibility, string Body, DateTime CreatedAt);
public sealed record DisputeAttachmentView(Guid Id, string Visibility, string FileName, string ContentType, long Size, DateTime CreatedAt);
public sealed record DisputeTransitionView(string? FromStatus, string ToStatus, string Action, DateTime CreatedAt);
public sealed record DisputeDetail(DisputeView Case, IReadOnlyList<DisputeMessageView> Messages,
    IReadOnlyList<DisputeAttachmentView> Attachments, IReadOnlyList<DisputeTransitionView> Transitions);
