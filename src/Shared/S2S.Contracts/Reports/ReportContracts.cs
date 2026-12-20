using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Reports;

public sealed record ReportRangeRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? CampaignId = null,
    Guid? PublisherId = null,
    Guid? AdvertiserId = null,
    Guid? ProductId = null,
    string? ProductCategory = null);

public sealed record ReportMetricView(
    long Clicks,
    long Conversions,
    decimal ConversionRate,
    decimal Revenue,
    decimal Commission,
    long SuspiciousCount,
    long UnitsSold,
    decimal ProductRevenue,
    long UniqueProducts);

public sealed record ReportBreakdownView(
    Guid? CampaignId,
    Guid? PublisherId,
    long Clicks,
    long Conversions,
    decimal Revenue,
    decimal Commission,
    long UnitsSold,
    decimal ProductRevenue,
    long UniqueProducts);

public sealed record ProductPerformanceView(
    Guid? ProductId,
    string Sku,
    string ProductName,
    string? Category,
    string Currency,
    long Conversions,
    long UnitsSold,
    decimal GrossRevenue,
    decimal DiscountAmount,
    decimal NetRevenue,
    decimal AverageUnitPrice);

public sealed record ProductCategoryPerformanceView(
    string Category,
    string Currency,
    long UniqueProducts,
    long Conversions,
    long UnitsSold,
    decimal GrossRevenue,
    decimal DiscountAmount,
    decimal NetRevenue,
    decimal RevenueShare);

public sealed record ExportReportRequest(
    string ReportType,
    ReportRangeRequest Range,
    string Format,
    RevenueGridRequest? Grid = null);

// Tách tác vụ xuất khỏi dữ liệu báo cáo để theo dõi tiến độ và thời hạn tải tệp.
public sealed record ExportTaskView(
    Guid TaskId,
    string ReportType,
    AsyncTaskStatus Status,
    string? ResultUrl,
    string? ErrorMessage,
    int ProgressPercent = 0,
    int Attempt = 0,
    DateTime? AsOf = null,
    DateTime? ExpiresAt = null,
    long? SizeBytes = null,
    bool CanDownload = false,
    string Format = "csv");
