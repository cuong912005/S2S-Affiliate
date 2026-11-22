using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Invoices;

// Một hóa đơn chỉ dùng một tiền tệ để tổng thanh toán có ý nghĩa nhất quán.
[TableName("invoices")]
public sealed class InvoiceEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_invoices_publisher")]
    public Guid PublisherId { get; set; }

    [RequiredField]
    public DateOnly PeriodFrom { get; set; }

    [RequiredField]
    public DateOnly PeriodTo { get; set; }

    [RequiredField]
    public decimal TotalAmount { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";

    [RequiredField]
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;

    public DateTime? IssuedAt { get; set; }

    public DateTime? PaidAt { get; set; }

    [MaxLengthField(200)]
    public string? PaymentReference { get; set; }
}
