using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using S2S.Core.Business.Authentication;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Management.Api.Authentication;

public sealed record GoogleOAuthState(string CodeChallenge, string State, OAuthLinkContext? Link);

public sealed class GoogleOAuthFlow(IDataProtectionProvider protection, IOptions<GoogleOAuthOptions> options)
{
    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector("S2S.GoogleOAuth.Request.v1").ToTimeLimitedDataProtector();
    public GoogleOAuthOptions Options => options.Value;

    // Bảo vệ state trước khi chuyển trình duyệt sang Google để client không sửa ngữ cảnh liên kết.
    public string Prepare(GoogleOAuthState state)
    {
        if (!Options.Enabled) throw new DomainException("oauth_disabled", "Đăng nhập Google chưa được cấu hình.", 503);
        if (!OAuthBusiness.ValidChallenge(state.CodeChallenge) || !OAuthBusiness.ValidState(state.State))
            throw new DomainException("oauth_invalid_request", "Yêu cầu OAuth không hợp lệ.", 400);
        var request = _protector.Protect(JsonSerializer.Serialize(state), TimeSpan.FromMinutes(5));
        return QueryHelpers.AddQueryString(Options.PublicBaseUrl.TrimEnd('/') + "/api/v1/auth/oauth/google/start", "request", request);
    }

    // Đọc và kiểm tra yêu cầu OAuth đã được bảo vệ.
    public GoogleOAuthState Read(string request)
    {
        if (string.IsNullOrEmpty(request) || request.Length > 8192) throw new FormatException("Invalid OAuth request.");
        return JsonSerializer.Deserialize<GoogleOAuthState>(_protector.Unprotect(request)) ?? throw new FormatException("Invalid OAuth request.");
    }

    // Chỉ chuyển về giao diện cấu hình để kết quả OAuth không bị dùng làm open redirect.
    public string FrontendRedirect(string? code = null, string? state = null, string? error = null)
    {
        var values = new Dictionary<string, string?> { ["code"] = code, ["state"] = state, ["error"] = error };
        var fragment = QueryHelpers.AddQueryString("", values.Where(x => x.Value is not null));
        return Options.FrontendBaseUrl.TrimEnd('/') + "/oauth/callback#" + fragment.TrimStart('?');
    }
}
