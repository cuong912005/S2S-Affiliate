using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Auth;

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record LoginResponse(
    Guid UserId,
    string Email,
    SystemRole Role,
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt);

public sealed record CurrentUserResponse(
    Guid UserId,
    string Email,
    SystemRole Role,
    IReadOnlySet<string> Permissions);

public sealed record LogoutResponse(bool Revoked);

public sealed record PermissionAuthorizationRequest(string Permission);
