using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Invoices;

// Giữ tiền tệ xuyên yêu cầu và kết quả để không cộng nhầm công nợ khác đơn vị.
public sealed record GenerateInvoiceRequest(
    Guid PublisherId,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    string Currency = "VND");

public sealed record InvoiceView(
    Guid Id,
    Guid PublisherId,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    decimal TotalAmount,
    InvoiceStatus Status,
    DateTime? IssuedAt,
    DateTime? PaidAt,
    string? PaymentReference = null,
    string Currency = "VND");

public sealed record InvoiceLineView(
    Guid Id,
    Guid InvoiceId,
    Guid ConversionId,
    string OrderId,
    decimal OrderAmount,
    decimal CommissionAmount,
    string Currency = "VND");

public sealed record MarkInvoicePaidRequest(DateTime PaidAt, string? PaymentReference);
