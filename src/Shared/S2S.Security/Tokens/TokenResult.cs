namespace S2S.Security.Tokens;

// Trả hạn access token cùng hai token để client biết khi nào cần gia hạn phiên.
public sealed record TokenResult(string AccessToken, string RefreshToken, DateTime ExpiresAt);
