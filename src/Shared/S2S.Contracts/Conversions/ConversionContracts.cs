using S2S.SharedKernel.Enums;
using S2S.Contracts.Common;

namespace S2S.Contracts.Conversions;

public sealed record ConversionItemView(
    Guid Id,
    Guid? ProductId,
    string Sku,
    string ProductName,
    string? Category,
    int Quantity,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal LineAmount,
    string Currency);

public sealed record ConversionView(
    Guid Id,
    Guid? ClickId,
    Guid CampaignId,
    Guid? PublisherId,
    Guid? ConversionTypeId,
    Guid? ProductId,
    string OrderId,
    string? ProductSku,
    string? ProductName,
    int Quantity,
    decimal? UnitPrice,
    decimal OrderAmount,
    string Currency,
    decimal CommissionAmount,
    decimal RefundedAmount,
    decimal FraudScore,
    ConversionStatus Status,
    DateTime ConvertedAt,
    string? MetadataJson,
    string? ApprovalNote,
    string? RejectionReason,
    Guid? ReviewedBy,
    DateTime? ReviewedAt,
    string? LastChangeReason,
    IReadOnlyList<ConversionItemView>? Items = null) : VersionedView;

public sealed record ApproveConversionRequest(string? Note) : VersionedRequest;

public sealed record RejectConversionRequest(string Reason) : VersionedRequest;

public sealed record MarkFraudConversionRequest(string Reason) : VersionedRequest;

public sealed record CancelConversionRequest(string Reason) : VersionedRequest;

public sealed record RefundConversionRequest(decimal RefundAmount, string Reason) : VersionedRequest;

public sealed record AdjustConversionAmountRequest(decimal Amount, string Reason) : VersionedRequest;

// Mỗi đơn trong batch giữ phiên bản riêng để một trang cũ không duyệt nhầm đơn vừa được sửa.
public sealed record BulkApproveConversionsRequest(IReadOnlyList<Guid> ConversionIds, string? Note)
{
    public IReadOnlyDictionary<Guid, string>? RowVersions { get; init; }
}
