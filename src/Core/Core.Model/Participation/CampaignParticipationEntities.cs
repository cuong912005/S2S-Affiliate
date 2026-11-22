using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Participation;

// Lưu phiên bản điều khoản đã chấp thuận để truy vết quyền tham gia theo đúng chính sách lúc đó.
[TableName("campaign_applications")]
public sealed class CampaignApplicationEntity : BaseEntity<Guid>
{
    public Guid CampaignId { get; set; }
    public Guid PublisherId { get; set; }
    public string ChannelUrl { get; set; } = "";
    public string TrafficType { get; set; } = "";
    public int TermsVersion { get; set; }
    public CampaignApplicationStatus Status { get; set; }
    public DateTime SubmittedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? Reason { get; set; }
}

[TableName("campaign_memberships")]
public sealed class CampaignMembershipEntity : BaseEntity<Guid>
{
    public Guid CampaignId { get; set; }
    public Guid PublisherId { get; set; }
    public CampaignMembershipStatus Status { get; set; }
    public string Origin { get; set; } = "Application";
    public int TermsVersion { get; set; }
    public string? Reason { get; set; }
}
