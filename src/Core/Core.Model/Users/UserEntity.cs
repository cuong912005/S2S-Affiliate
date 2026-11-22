using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Users;

[TableName("users")]
public sealed class UserEntity : BaseEntity<Guid>
{
    [RequiredField]
    [UniqueField]
    [MaxLengthField(320)]
    public string Email { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(500)]
    public string PasswordHash { get; set; } = string.Empty;

    [MaxLengthField(200)]
    public string? DisplayName { get; set; }

    [MaxLengthField(30)]
    public string? PhoneNumber { get; set; }

    [MaxLengthField(200)]
    public string? CompanyName { get; set; }

    [RequiredField]
    public SystemRole Role { get; set; }

    [RequiredField]
    public UserStatus Status { get; set; } = UserStatus.Active;

    public int FailedLoginCount { get; set; }

    public DateTime? LockedUntil { get; set; }

    [MaxLengthField(500)]
    public string? RefreshTokenHash { get; set; }

    public DateTime? RefreshTokenExpiresAt { get; set; }

    public DateTime? LastLoginAt { get; set; }

    // Tăng phiên bản khi thu hồi phiên để JWT chưa hết hạn cũng không còn được chấp nhận.
    public int TokenVersion { get; set; } = 1;
}
