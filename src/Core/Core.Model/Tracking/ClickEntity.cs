using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Tracking;

[TableName("clicks")]
public sealed class ClickEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("tracking_links", "id")]
    [IndexField(Name = "idx_clicks_tracking_link")]
    public Guid TrackingLinkId { get; set; }

    [RequiredField]
    [ForeignKeyField("campaigns", "id")]
    [IndexField(Name = "idx_clicks_campaign")]
    public Guid CampaignId { get; set; }

    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_clicks_publisher")]
    public Guid PublisherId { get; set; }

    [RequiredField]
    [UniqueField]
    [MaxLengthField(80)]
    public string ClickCode { get; set; } = string.Empty;

    [MaxLengthField(200)]
    public string? Source { get; set; }

    [MaxLengthField(200)]
    public string? SubId { get; set; }

    // Phân biệt click cũ chưa chụp nguồn với click mới có nguồn thật sự để trống.
    public bool SourceSnapshotCaptured { get; set; }

    [MaxLengthField(100)]
    public string? IpAddress { get; set; }

    [MaxLengthField(1000)]
    public string? UserAgent { get; set; }

    [MaxLengthField(1000)]
    public string? Referrer { get; set; }

    public decimal? FraudScore { get; set; }

    [RequiredField]
    public ClickStatus Status { get; set; } = ClickStatus.Received;

    [RequiredField]
    [IndexField(Name = "idx_clicks_clicked_at")]
    public DateTime ClickedAt { get; set; }
}
