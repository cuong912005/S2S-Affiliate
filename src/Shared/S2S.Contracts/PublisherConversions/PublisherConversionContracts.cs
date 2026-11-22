using S2S.SharedKernel.Enums;

namespace S2S.Contracts.PublisherConversions;

public sealed record PublisherConversionView(Guid Id, Guid CampaignId, string CampaignName, string OrderId,
    DateTime ConvertedAt, decimal OrderAmount, decimal CommissionAmount, decimal RefundedAmount, string Currency,
    ConversionStatus Status, string EarningsStage, string PublicReasonCode, Guid? InvoiceId,
    string? InvoiceStatus, bool HistoryIsPartial);

public sealed record PublisherConversionHistoryView(long Id, DateTime OccurredAt, ConversionStatus Status,
    decimal OrderAmount, decimal CommissionAmount, string Currency, string PublicReasonCode, Guid? InvoiceId,
    bool IsLegacySnapshot);

// Báo lịch sử thiếu hoặc bị cắt để Publisher không hiểu nhầm danh sách hiện tại là toàn bộ diễn biến.
public sealed record PublisherConversionTimeline(Guid ConversionId, bool IsPartial, bool IsTruncated,
    IReadOnlyList<PublisherConversionHistoryView> Items);
