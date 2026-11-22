using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Model.Campaigns;

[TableName("campaigns")]
[ReadViewName("vw_core_campaigns")]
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

    public CampaignParticipationMode ParticipationMode { get; set; } = CampaignParticipationMode.Open;

    public int TermsVersion { get; set; } = 1;

    [MaxLengthField(500)]
    public string? PostbackApiKeyHash { get; set; }

    [MaxLengthField(500)]
    public string? PostbackSecret { get; set; }

    // Ràng buộc phần trăm tại model để mọi đường cập nhật đều không vượt giá trị đơn.
    public void ConfigureCommission(CommissionType commissionType, decimal commissionValue)
    {
        if (commissionValue <= 0)
        {
            throw new DomainException("invalid_commission", "Hoa hong phai lon hon 0.");
        }

        if (commissionType == CommissionType.Percent && commissionValue > 100)
        {
            throw new DomainException("invalid_commission_percent", "Hoa hong phan tram khong duoc vuot qua 100.");
        }

        CommissionType = commissionType;
        CommissionValue = commissionValue;
    }

    // Làm tròn hoa hồng tại điểm tính để các luồng ghi đơn dùng cùng kết quả.
    public decimal CalculateCommission(decimal orderAmount)
    {
        if (orderAmount < 0)
        {
            throw new DomainException("invalid_order_amount", "Gia tri don hang khong duoc am.");
        }

        return CommissionType == CommissionType.Percent
            ? Math.Round(orderAmount * CommissionValue / 100, 2, MidpointRounding.AwayFromZero)
            : CommissionValue;
    }

    // Chiến dịch đã kết thúc không được mở lại để giữ vòng đời và số liệu kỳ cũ ổn định.
    public void TransitionTo(CampaignStatus targetStatus, DateOnly today)
    {
        if (Status == CampaignStatus.Ended && targetStatus != CampaignStatus.Ended)
        {
            throw DomainException.Conflict("campaign_ended", "Chien dich da ket thuc nen khong the mo lai.");
        }

        if (targetStatus == CampaignStatus.Active && EndDate.HasValue && EndDate.Value < today)
        {
            throw new DomainException("campaign_expired", "Chien dich da qua ngay ket thuc.");
        }

        Status = targetStatus;
    }
}
