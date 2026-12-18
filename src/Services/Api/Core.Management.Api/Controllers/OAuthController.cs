using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using S2S.Contracts.Auth;
using S2S.Contracts.Common;
using S2S.Core.Business.Authentication;
using S2S.Core.Management.Api.Authentication;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/auth/oauth")]
[EnableRateLimiting("oauth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OAuthController(GoogleOAuthFlow flow, OAuthBusiness business) : ControllerBase
{
    // Liệt kê nhà cung cấp đăng nhập bên ngoài được bật.
    [AllowAnonymous, HttpGet("providers")]
    public ActionResult<ApiResponse<OAuthProviderResponse[]>> Providers() =>
        Ok(ApiResponse<OAuthProviderResponse[]>.Ok([new("google", "Google", flow.Options.Enabled)]));

    // Chuẩn bị yêu cầu đăng nhập qua Google.
    [AllowAnonymous, HttpPost("google/prepare")]
    public ActionResult<ApiResponse<OAuthPrepareResponse>> Prepare(OAuthPrepareRequest request) =>
        Ok(ApiResponse<OAuthPrepareResponse>.Ok(new(flow.Prepare(new(request.CodeChallenge, request.State, null)))));

    // Chuẩn bị liên kết dưới phiên đã đăng nhập để không gắn Google vào tài khoản do client tự chọn.
    [Authorize, HttpPost("google/link")]
    public async Task<ActionResult<ApiResponse<OAuthPrepareResponse>>> Link(OAuthPrepareRequest request, CancellationToken ct)
    {
        var link = await business.PrepareLinkAsync(request.CurrentPassword, ct);
        return Ok(ApiResponse<OAuthPrepareResponse>.Ok(new(flow.Prepare(new(request.CodeChallenge, request.State, link)))));
    }

    // Bắt đầu xác thực với Google.
    [AllowAnonymous, HttpGet("google/start")]
    public IActionResult Start([FromQuery] string request)
    {
        if (!flow.Options.Enabled) return StatusCode(503, ApiResponse<object>.Fail("oauth_disabled", "Đăng nhập Google chưa được cấu hình."));
        try
        {
            _ = flow.Read(request);
            return Challenge(new AuthenticationProperties { Items = { ["flow"] = request } }, GoogleOAuthOptions.Scheme);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return BadRequest(ApiResponse<object>.Fail("oauth_invalid_request", "Phiên OAuth không hợp lệ hoặc đã hết hạn."));
        }
    }

    // Mã callback phải đổi kèm PKCE verifier để bên giữ URL đơn thuần không tạo được phiên.
    [AllowAnonymous, HttpPost("exchange")]
    public async Task<ActionResult<ApiResponse<OAuthExchangeResponse>>> Exchange(OAuthExchangeRequest request, CancellationToken ct) =>
        Ok(ApiResponse<OAuthExchangeResponse>.Ok(await business.ExchangeAsync(request, ct)));

    // Liệt kê danh tính bên ngoài đã liên kết.
    [Authorize, HttpGet("identities")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ExternalIdentityResponse>>>> Identities(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<ExternalIdentityResponse>>.Ok(await business.ListAsync(ct)));

    // Gỡ liên kết Google và thu hồi phiên hiện tại.
    [Authorize, HttpDelete("google/link")]
    public async Task<ActionResult<ApiResponse<LogoutResponse>>> Unlink(OAuthUnlinkRequest request, CancellationToken ct)
    {
        await business.UnlinkAsync(request.CurrentPassword, ct);
        return Ok(ApiResponse<LogoutResponse>.Ok(new(true)));
    }
}
