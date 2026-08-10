namespace S2S.SharedKernel.Events;

public static class KafkaTopics
{
    public const string ClickReceived = "click.received";
    public const string ConversionCreated = "conversion.created";
    public const string FraudEvaluated = "fraud.evaluated";
    public const string ReconciliationRequested = "reconciliation.requested";
    public const string InvoiceGenerateRequested = "invoice.generate.requested";
    public const string ReportExportRequested = "report.export.requested";
}
