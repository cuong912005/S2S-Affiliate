using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Conversions;

public sealed record ConversionView(
    Guid Id,
    Guid? ClickId,
    Guid CampaignId,
    string OrderId,
    decimal OrderAmount,
    decimal CommissionAmount,
    decimal FraudScore,
    ConversionStatus Status,
    DateTime ConvertedAt);

public sealed record ApproveConversionRequest(string? Note);

public sealed record RejectConversionRequest(string Reason);

public sealed record BulkApproveConversionsRequest(IReadOnlyList<Guid> ConversionIds, string? Note);
