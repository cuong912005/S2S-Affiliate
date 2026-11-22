namespace S2S.Core.Model.Disputes;

public sealed class DisputeEntity
{
    public Guid Id { get; set; }
    public Guid CampaignId { get; set; }
    public Guid PublisherId { get; set; }
    public Guid AdvertiserId { get; set; }
    public Guid? ConversionId { get; set; }
    public string Kind { get; set; } = "Conversion";
    public string? OrderReference { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Open";
    public Guid? AssigneeId { get; set; }
    // Giữ riêng cờ tạm giữ tiền vì kết luận vụ việc và việc áp quyết định có thể hoàn tất khác lúc.
    public bool HoldActive { get; set; }
    public DateTime ResponseDueAt { get; set; }
    public string DeadlineTimezone { get; set; } = "Asia/Ho_Chi_Minh";
    public string? Resolution { get; set; }
    public string? ResolutionApplicationStatus { get; set; }
    public Guid? DecisionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
