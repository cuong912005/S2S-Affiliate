using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Invoices;

public sealed record GenerateInvoiceRequest(
    Guid PublisherId,
    DateOnly PeriodFrom,
    DateOnly PeriodTo);

public sealed record InvoiceView(
    Guid Id,
    Guid PublisherId,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    decimal TotalAmount,
    InvoiceStatus Status,
    DateTime? IssuedAt,
    DateTime? PaidAt,
    string? PaymentReference = null);

public sealed record InvoiceLineView(
    Guid Id,
    Guid InvoiceId,
    Guid ConversionId,
    string OrderId,
    decimal OrderAmount,
    decimal CommissionAmount);

public sealed record MarkInvoicePaidRequest(DateTime PaidAt, string? PaymentReference);
