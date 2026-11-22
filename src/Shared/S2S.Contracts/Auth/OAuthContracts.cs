namespace S2S.Contracts.Auth;

// Tách mã đổi phiên và PKCE verifier để URL callback tự nó không đủ cấp quyền đăng nhập.
public sealed record OAuthProviderResponse(string Id, string Name, bool Enabled);
public sealed record OAuthPrepareRequest(string CodeChallenge, string State, string? CurrentPassword = null);
public sealed record OAuthPrepareResponse(string AuthorizationUrl);
public sealed record OAuthExchangeRequest(string Code, string CodeVerifier);
public sealed record OAuthExchangeResponse(bool Linked, LoginResponse? Session);
public sealed record OAuthUnlinkRequest(string CurrentPassword);
public sealed record ExternalIdentityResponse(string Provider, string Email, DateTime LinkedAt);
