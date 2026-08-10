using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Campaigns;

[TableName("campaigns")]
public sealed class CampaignEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_campaigns_advertiser")]
    public Guid AdvertiserId { get; set; }

    [RequiredField]
    [UniqueField]
    [MaxLengthField(80)]
    public string CampaignCode { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(200)]
    public string Name { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(1000)]
    public string LandingUrl { get; set; } = string.Empty;

    [RequiredField]
    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;

    [RequiredField]
    public CommissionType CommissionType { get; set; }

    [RequiredField]
    public decimal CommissionValue { get; set; }

    [RequiredField]
    public DateOnly StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    [MaxLengthField(500)]
    public string? PostbackApiKeyHash { get; set; }

    [MaxLengthField(500)]
    public string? PostbackSecret { get; set; }
}
