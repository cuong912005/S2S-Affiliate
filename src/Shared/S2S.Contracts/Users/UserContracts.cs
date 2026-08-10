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
