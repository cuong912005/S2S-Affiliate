using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.PublisherConversions;

// Read model chỉ mang dữ liệu công khai cho Publisher, tách khỏi thông tin quản trị của đơn.
[TableName("vw_publisher_conversions")]
public sealed class PublisherConversionReadEntity : BaseEntity<Guid>
{
    public Guid PublisherId { get; set; }
    public Guid CampaignId { get; set; }
    public string CampaignName { get; set; } = "";
    public string OrderId { get; set; } = "";
    public DateTime ConvertedAt { get; set; }
    public decimal OrderAmount { get; set; }
    public decimal CommissionAmount { get; set; }
    public decimal RefundedAmount { get; set; }
    public string Currency { get; set; } = "";
    public ConversionStatus Status { get; set; }
    public string EarningsStage { get; set; } = "";
    public string PublicReasonCode { get; set; } = "";
    public Guid? InvoiceId { get; set; }
    public InvoiceStatus? InvoiceStatus { get; set; }
    public bool HistoryIsPartial { get; set; }
}
