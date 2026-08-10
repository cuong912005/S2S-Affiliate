namespace S2S.Security.Tokens;

public sealed record TokenResult(string AccessToken, string RefreshToken, DateTime ExpiresAt);
