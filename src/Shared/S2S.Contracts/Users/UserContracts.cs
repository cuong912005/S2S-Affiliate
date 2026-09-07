using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Users;

public sealed record CreateUserRequest(
    string Email,
    string Password,
    SystemRole Role,
    string? DisplayName);

public sealed record UpdateUserRequest(
    string? DisplayName,
    UserStatus Status);

public sealed record UpdateUserRolesRequest(SystemRole Role);

public sealed record UserView(
    Guid Id,
    string Email,
    string? DisplayName,
    SystemRole Role,
    UserStatus Status,
    int FailedLoginCount,
    DateTime? LockedUntil,
    DateTime CreatedAt);

public sealed record UserProfileView(
    Guid Id,
    string Email,
    string? DisplayName,
    string? PhoneNumber,
    string? CompanyName,
    SystemRole Role,
    DateTime? LastLoginAt);

public sealed record UpdateUserProfileRequest(
    string? DisplayName,
    string? PhoneNumber,
    string? CompanyName);

public sealed record UserSettingsView(
    string Locale,
    string Timezone,
    bool EmailNotificationsEnabled,
    bool WeeklyReportEnabled,
    bool ProductUpdatesEnabled);

public sealed record UpdateUserSettingsRequest(
    string Locale,
    string Timezone,
    bool EmailNotificationsEnabled,
    bool WeeklyReportEnabled,
    bool ProductUpdatesEnabled);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
