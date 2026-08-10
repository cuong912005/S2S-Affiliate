using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Events;

public sealed record ClickReceivedEvent(
    Guid ClickId,
    Guid TrackingLinkId,
    Guid CampaignId,
    Guid PublisherId,
    string? IpAddress,
    string? UserAgent,
    DateTime ClickedAt) : IntegrationEvent;

public sealed record ConversionCreatedEvent(
    Guid ConversionId,
    Guid? ClickId,
    Guid CampaignId,
    Guid? PublisherId,
    string OrderId,
    decimal OrderAmount,
    decimal CommissionAmount,
    DateTime ConvertedAt) : IntegrationEvent;

public sealed record FraudEvaluatedEvent(
    string ObjectType,
    Guid ObjectId,
    FraudDecision Decision,
    decimal RiskScore,
    IReadOnlyList<string> MatchedRules) : IntegrationEvent;

public sealed record ReconciliationRequestedEvent(
    Guid ReconciliationId,
    Guid CampaignId,
    string ObjectStorageKey) : IntegrationEvent;

public sealed record InvoiceGenerateRequestedEvent(
    Guid RequestId,
    Guid PublisherId,
    DateOnly PeriodFrom,
    DateOnly PeriodTo) : IntegrationEvent;

public sealed record ReportExportRequestedEvent(
    Guid TaskId,
    string ReportType,
    string Format,
    DateOnly FromDate,
    DateOnly ToDate) : IntegrationEvent;
