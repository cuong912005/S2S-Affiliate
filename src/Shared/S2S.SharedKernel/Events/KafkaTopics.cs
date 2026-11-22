namespace S2S.SharedKernel.Events;

// Tập trung tên topic để producer và consumer không lệch hợp đồng định tuyến sự kiện.
public static class KafkaTopics
{
    public const string ClickReceived = "click.received";
    public const string ConversionCreated = "conversion.created";
    public const string ConversionApproved = "conversion.approved";
    public const string ConversionRejected = "conversion.rejected";
    public const string ConversionFraud = "conversion.fraud";
    public const string ConversionCancelled = "conversion.cancelled";
    public const string ConversionRefunded = "conversion.refunded";
    public const string ConversionAdjusted = "conversion.adjusted";
    public const string ConversionPaid = "conversion.paid";
    public const string ConversionReopened = "conversion.reopened";
    public const string FraudReviewResolved = "fraud.review.resolved.v1";
    public const string FraudReviewApplied = "fraud.review.applied.v1";
    public const string FraudEvaluated = "fraud.evaluated";
    public const string ReconciliationReadRequested = "reconciliation.read.requested";
    public const string ReconciliationReadCompleted = "reconciliation.read.completed";
    public const string ReconciliationCompareRequested = "reconciliation.compare.requested";
    public const string ReconciliationExportRequested = "reconciliation.export.requested";
    public const string ReconciliationCompleted = "reconciliation.completed";
    public const string ReconciliationFailed = "reconciliation.failed";
    public const string ReconciliationDeadLetter = "reconciliation.dead-letter";
    public const string InvoiceGenerateRequested = "invoice.generate.requested";
    public const string ReportExportRequested = "report.export.requested";
    public const string ReportExportRetry = "report.export.retry";
    public const string ReportExportDeadLetter = "report.export.dead-letter";
    public const string NotificationRequested = "notification.requested";
    public const string NotificationDeadLetter = "notification.dead-letter";

    public static readonly IReadOnlyList<string> ConversionChanged =
    [
        ConversionApproved,
        ConversionRejected,
        ConversionFraud,
        ConversionCancelled,
        ConversionRefunded,
        ConversionAdjusted,
        ConversionPaid,
        ConversionReopened
    ];
}
