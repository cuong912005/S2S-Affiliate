namespace S2S.Security.Tokens;

// Tách hạn access và refresh token để cân bằng thời gian truy cập với vòng đời đăng nhập.
public sealed class JwtOptions
{
    public string Issuer { get; set; } = "s2s-affiliate";

    public string Audience { get; set; } = "s2s-affiliate";

    public string Secret { get; set; } = "change-this-development-secret-at-least-32-characters";

    public int AccessTokenMinutes { get; set; } = 60;

    public int RefreshTokenDays { get; set; } = 7;
}
