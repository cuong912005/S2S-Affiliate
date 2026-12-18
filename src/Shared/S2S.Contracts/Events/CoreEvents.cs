using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Events;

public sealed record ClickReceivedEvent(
    Guid ClickId,
    Guid TrackingLinkId,
    Guid CampaignId,
    Guid PublisherId,
    string? IpAddress,
    string? UserAgent,
    DateTime ClickedAt) : IntegrationEvent
{
    public string? Source { get; init; }
    public string? SubId { get; init; }
}

public sealed record ConversionCreatedEvent(
    Guid ConversionId,
    Guid? ClickId,
    Guid CampaignId,
    Guid? PublisherId,
    string OrderId,
    decimal OrderAmount,
    decimal CommissionAmount,
    DateTime ConvertedAt) : IntegrationEvent
{
    // Ngữ cảnh ghi nhận chuyển đổi bất biến được lấy từ lượt nhấp đã lưu, độc lập với trạng thái hiện tại của liên kết.
    // Các trường mới chấp nhận null để tương thích với sự kiện v1 cũ.
    public DateTime? ClickedAt { get; init; }
    public string? IpAddress { get; init; }
    public string? UserAgent { get; init; }
    public string? Currency { get; init; }
    public string? Source { get; init; }
    public string? SubId { get; init; }
    public bool? SignatureValid { get; init; }
}

// Mang giá trị trước và sau để consumer biết tác động của thay đổi mà không đọc lại đơn đang tiếp tục biến động.
public sealed record ConversionChangedEvent(
    Guid ConversionId,
    Guid CampaignId,
    Guid? PublisherId,
    string OrderId,
    string ChangeType,
    ConversionStatus PreviousStatus,
    ConversionStatus Status,
    decimal PreviousOrderAmount,
    decimal OrderAmount,
    decimal PreviousCommissionAmount,
    decimal CommissionAmount,
    decimal RefundedAmount,
    string Currency,
    string? Reason,
    Guid? ChangedBy,
    DateTime ChangedAt) : IntegrationEvent;

public sealed record FraudEvaluatedEvent(
    string ObjectType,
    Guid ObjectId,
    FraudDecision Decision,
    decimal RiskScore,
    IReadOnlyList<string> MatchedRules,
    Guid? EvaluationId = null,
    IReadOnlyList<string>? ReasonCodes = null,
    decimal? RuleScore = null,
    decimal? ModelScore = null,
    string? RuleVersion = null,
    string? ModelVersion = null,
    string FeatureSchemaVersion = "fraud_features_v1",
    DateTime? EvaluatedAt = null,
    string DecisionAction = "Allow",
    int? PolicyVersion = null,
    string? ScoringMode = null,
    decimal? MlProbability = null) : IntegrationEvent;

public sealed record ReconciliationReadRequestedEvent(Guid ReconciliationId, Guid TaskId, Guid CampaignId, string ObjectStorageKey) : IntegrationEvent;
public sealed record ReconciliationReadCompletedEvent(Guid ReconciliationId, Guid TaskId, int TotalRows, int ValidRows, int InvalidRows) : IntegrationEvent;
public sealed record ReconciliationCompareRequestedEvent(Guid ReconciliationId, Guid TaskId, Guid CampaignId) : IntegrationEvent;
public sealed record ReconciliationExportRequestedEvent(Guid ReconciliationId, Guid TaskId) : IntegrationEvent;
public sealed record ReconciliationCompletedEvent(Guid ReconciliationId, Guid TaskId, int TotalRows, int MatchedRows, int MismatchedRows) : IntegrationEvent;
public sealed record ReconciliationFailedEvent(Guid ReconciliationId, Guid TaskId, string ErrorCode, string ErrorMessage) : IntegrationEvent;
public sealed record ReconciliationDeadLetterEvent(Guid ReconciliationId, Guid TaskId, string ErrorCode, string ErrorMessage, DateTime FailedAt) : IntegrationEvent;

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
