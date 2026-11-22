using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Invoices;

// Chốt số tiền từng đơn để thay đổi về sau không âm thầm làm lệch hóa đơn đã lập.
[TableName("invoice_lines")]
public sealed class InvoiceLineEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("invoices", "id")]
    [IndexField(Name = "idx_invoice_lines_invoice")]
    public Guid InvoiceId { get; set; }

    [RequiredField]
    [ForeignKeyField("conversions", "id")]
    [UniqueField]
    public Guid ConversionId { get; set; }

    [RequiredField]
    [MaxLengthField(120)]
    public string OrderId { get; set; } = string.Empty;

    [RequiredField]
    public decimal OrderAmount { get; set; }

    [RequiredField]
    public decimal CommissionAmount { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";
}
