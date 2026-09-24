using S2S.SharedKernel.Enums;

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
    IReadOnlyList<ConversionItemView>? Items = null);

public sealed record ApproveConversionRequest(string? Note);

public sealed record RejectConversionRequest(string Reason);

public sealed record MarkFraudConversionRequest(string Reason);

public sealed record CancelConversionRequest(string Reason);

public sealed record RefundConversionRequest(decimal RefundAmount, string Reason);

public sealed record AdjustConversionAmountRequest(decimal Amount, string Reason);

public sealed record BulkApproveConversionsRequest(IReadOnlyList<Guid> ConversionIds, string? Note);
