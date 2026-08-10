using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Conversions;

[TableName("conversions")]
public sealed class ConversionEntity : BaseEntity<Guid>
{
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
