using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Conversions;

[TableName("conversions")]
[ReadViewName("vw_core_conversions")]
public sealed class ConversionEntity : BaseEntity<Guid>
{
    [ForeignKeyField("conversion_types", "id")]
    [IndexField(Name = "idx_conversions_conversion_type")]
    public Guid? ConversionTypeId { get; set; }

    [ForeignKeyField("products", "id")]
    [IndexField(Name = "idx_conversions_product")]
    public Guid? ProductId { get; set; }

    [ForeignKeyField("clicks", "id")]
    public Guid? ClickId { get; set; }

    [RequiredField]
    [ForeignKeyField("campaigns", "id")]
    [IndexField(Name = "idx_conversions_campaign")]
    public Guid CampaignId { get; set; }

    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_conversions_publisher")]
    public Guid? PublisherId { get; set; }

    [RequiredField]
    [MaxLengthField(120)]
    public string OrderId { get; set; } = string.Empty;

    [MaxLengthField(100)]
    public string? ProductSku { get; set; }

    [MaxLengthField(250)]
    public string? ProductName { get; set; }

    [RequiredField]
    public int Quantity { get; set; } = 1;

    public decimal? UnitPrice { get; set; }

    [RequiredField]
    public decimal OrderAmount { get; set; }

    [RequiredField]
    [MaxLengthField(10)]
    public string Currency { get; set; } = "VND";

    [RequiredField]
    public decimal CommissionAmount { get; set; }

    public decimal FraudScore { get; set; }

    [RequiredField]
    public ConversionStatus Status { get; set; } = ConversionStatus.Pending;

    [RequiredField]
    public DateTime ConvertedAt { get; set; }

    public string? MetadataJson { get; set; }

    [MaxLengthField(500)]
    public string? ApprovalNote { get; set; }

    [MaxLengthField(500)]
    public string? RejectionReason { get; set; }

    public Guid? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }
}
