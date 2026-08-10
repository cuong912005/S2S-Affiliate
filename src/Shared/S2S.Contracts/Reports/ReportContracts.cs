using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Reports;

public sealed record ReportRangeRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? CampaignId = null,
    Guid? PublisherId = null);

public sealed record ReportMetricView(
    long Clicks,
    long Conversions,
    decimal ConversionRate,
    decimal Revenue,
    decimal Commission,
    long SuspiciousCount);

public sealed record ReportBreakdownView(
    Guid? CampaignId,
    Guid? PublisherId,
    long Clicks,
    long Conversions,
    decimal Revenue,
    decimal Commission);

public sealed record ExportReportRequest(
    string ReportType,
    ReportRangeRequest Range,
    string Format);

public sealed record ExportTaskView(
    Guid TaskId,
    string ReportType,
    AsyncTaskStatus Status,
    string? ResultUrl,
    string? ErrorMessage);
