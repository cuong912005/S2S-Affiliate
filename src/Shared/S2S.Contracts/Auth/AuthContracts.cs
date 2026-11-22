using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Auth;

public sealed record LoginRequest(string Email, string Password, string? CaptchaId = null, string? CaptchaAnswer = null);

public sealed record LoginCaptchaResponse(string CaptchaId, string ImageDataUrl, DateTimeOffset ExpiresAt);

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record LoginResponse(
    Guid UserId,
    string Email,
    SystemRole Role,
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt);

// Trả bộ quyền của phiên để UI điều khiển thao tác theo cùng quyền được API kiểm tra.
public sealed record CurrentUserResponse(
    Guid UserId,
    string Email,
    SystemRole Role,
    IReadOnlySet<string> Permissions);

public sealed record LogoutResponse(bool Revoked);

public sealed record PermissionAuthorizationRequest(string Permission);
