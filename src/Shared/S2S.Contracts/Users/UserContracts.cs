using S2S.SharedKernel.Enums;
using S2S.Contracts.Common;

namespace S2S.Contracts.Users;

public sealed record CreateUserRequest(
    string Email,
    string Password,
    SystemRole Role,
    string? DisplayName);

public sealed record UpdateUserRequest(
    string? DisplayName,
    UserStatus Status) : VersionedRequest;

public sealed record UpdateUserRolesRequest(SystemRole Role) : VersionedRequest;

public sealed record UserView(
    Guid Id,
    string Email,
    string? DisplayName,
    SystemRole Role,
    UserStatus Status,
    int FailedLoginCount,
    DateTime? LockedUntil,
    DateTime CreatedAt) : VersionedView;

public sealed record UserProfileView(
    Guid Id,
    string Email,
    string? DisplayName,
    string? PhoneNumber,
    string? CompanyName,
    SystemRole Role,
    DateTime? LastLoginAt) : VersionedView;

public sealed record UpdateUserProfileRequest(
    string? DisplayName,
    string? PhoneNumber,
    string? CompanyName) : VersionedRequest;

public sealed record UserSettingsView(
    string Locale,
    string Timezone,
    bool EmailNotificationsEnabled,
    bool WeeklyReportEnabled,
    bool ProductUpdatesEnabled) : VersionedView;

public sealed record UpdateUserSettingsRequest(
    string Locale,
    string Timezone,
    bool EmailNotificationsEnabled,
    bool WeeklyReportEnabled,
    bool ProductUpdatesEnabled) : VersionedRequest;

// Yêu cầu mật khẩu hiện tại để một phiên bị chiếm không tự đổi thông tin đăng nhập lâu dài.
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
