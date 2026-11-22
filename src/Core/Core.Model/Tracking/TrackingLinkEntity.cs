using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Tracking;

// Nguồn trên link có thể đổi; click phải giữ snapshot riêng để không sửa lịch sử phân bổ.
[TableName("tracking_links")]
public sealed class TrackingLinkEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("campaigns", "id")]
    [IndexField(Name = "idx_tracking_links_campaign")]
    public Guid CampaignId { get; set; }

    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_tracking_links_publisher")]
    public Guid PublisherId { get; set; }

    [RequiredField]
    [UniqueField]
    [MaxLengthField(80)]
    public string TrackingCode { get; set; } = string.Empty;

    [MaxLengthField(200)]
    public string? Source { get; set; }

    [MaxLengthField(200)]
    public string? SubId { get; set; }

    [RequiredField]
    public TrackingLinkStatus Status { get; set; } = TrackingLinkStatus.Active;
}
