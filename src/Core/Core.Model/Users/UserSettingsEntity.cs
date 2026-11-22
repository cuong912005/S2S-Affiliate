using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Users;

// Lưu múi giờ riêng với ngôn ngữ vì cách hiển thị thời gian không suy ra từ locale.
[TableName("user_settings")]
public sealed class UserSettingsEntity : BaseEntity<Guid>
{
    public Guid UserId { get; set; }

    [RequiredField]
    [MaxLengthField(20)]
    public string Locale { get; set; } = "vi-VN";

    [RequiredField]
    [MaxLengthField(80)]
    public string Timezone { get; set; } = "Asia/Ho_Chi_Minh";

    public bool EmailNotificationsEnabled { get; set; } = true;

    public bool WeeklyReportEnabled { get; set; } = true;

    public bool ProductUpdatesEnabled { get; set; } = false;
}
