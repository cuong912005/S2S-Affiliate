namespace S2S.Core.Business.Disputes;

// Hạn phản hồi dùng lịch làm việc địa phương thay vì cộng cố định số giờ UTC.
public sealed class DisputeOptions
{
    public int FilingDays { get; set; } = 30;
    public int ResponseBusinessDays { get; set; } = 3;
    public string Timezone { get; set; } = "Asia/Ho_Chi_Minh";
    public string[] Holidays { get; set; } = [];
}
