namespace S2S.Core.Management.Api.Authentication;

public sealed class GoogleOAuthOptions
{
    public const string Scheme = "GoogleOAuth";
    public const string CallbackPath = "/api/v1/auth/oauth/google/callback";
    public bool Enabled { get; set; }
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string PublicBaseUrl { get; set; } = "http://localhost:8083";
    public string FrontendBaseUrl { get; set; } = "http://localhost:5173";

    // Giới hạn origin hợp lệ vì URL này là đích tin cậy của luồng đăng nhập ngoài.
    public static bool ValidBaseUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback)
        && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo);
}
