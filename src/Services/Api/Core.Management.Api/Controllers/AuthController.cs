using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Auth;
using S2S.Contracts.Common;
using S2S.Core.Business.Interfaces;
using S2S.Security.Authorization;
using S2S.Infrastructure.Authentication;
using Microsoft.AspNetCore.RateLimiting;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(IAuthBusiness authBusiness, ILoginCaptchaService captcha) : ControllerBase
{
    // Cấp mã CAPTCHA cho yêu cầu đăng nhập.
    [AllowAnonymous]
    [HttpGet("captcha")]
    [EnableRateLimiting("login-captcha")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ApiResponse<LoginCaptchaResponse>>> CaptchaAsync(CancellationToken cancellationToken)
    {
        return Ok(ApiResponse<LoginCaptchaResponse>.Ok(await captcha.IssueAsync(cancellationToken)));
    }

    // Xác thực mật khẩu và cấp thông tin phiên.
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> LoginAsync(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        await captcha.ValidateAsync(request.CaptchaId, request.CaptchaAnswer, cancellationToken);
        var result = await authBusiness.LoginAsync(request, cancellationToken);
        return Ok(ApiResponse<LoginResponse>.Ok(result, "Dang nhap thanh cong."));
    }

    // Gia hạn phiên bằng refresh token.
    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> RefreshAsync(
        [FromBody] RefreshTokenRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authBusiness.RefreshAsync(request, cancellationToken);
        return Ok(ApiResponse<LoginResponse>.Ok(result, "Lam moi phien dang nhap thanh cong."));
    }

    // Đăng xuất và thu hồi thông tin phiên.
    [Authorize]
    [HttpPost("logout")]
    public async Task<ActionResult<ApiResponse<LogoutResponse>>> LogoutAsync(CancellationToken cancellationToken)
    {
        await authBusiness.LogoutAsync(cancellationToken);
        return Ok(ApiResponse<LogoutResponse>.Ok(new LogoutResponse(true), "Da dang xuat va thu hoi phien dang nhap."));
    }

    // Kiểm tra quyền của phiên hiện tại.
    [Authorize]
    [HttpPost("authorize")]
    public async Task<ActionResult<ApiResponse<CurrentUserResponse>>> AuthorizePermissionAsync(
        [FromBody] PermissionAuthorizationRequest request,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Permission) || request.Permission.Length > 128)
            return BadRequest(ApiResponse<CurrentUserResponse>.Fail("invalid_permission", "Permission khong hop le."));
        var result = await authorization.AuthorizeAsync(User, null, PermissionPolicyProvider.PolicyName(request.Permission));
        if (!result.Succeeded) return Forbid();
        return Ok(ApiResponse<CurrentUserResponse>.Ok(await authBusiness.GetCurrentUserAsync(cancellationToken)));
    }

    // Đọc danh tính và quyền của phiên hiện tại.
    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<CurrentUserResponse>>> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        var result = await authBusiness.GetCurrentUserAsync(cancellationToken);
        return Ok(ApiResponse<CurrentUserResponse>.Ok(result));
    }
}
