using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Auth;
using S2S.Contracts.Common;
using S2S.Core.Business.Interfaces;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(IAuthBusiness authBusiness) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> LoginAsync(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authBusiness.LoginAsync(request, cancellationToken);
        return Ok(ApiResponse<LoginResponse>.Ok(result, "Dang nhap thanh cong."));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> RefreshAsync(
        [FromBody] RefreshTokenRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authBusiness.RefreshAsync(request, cancellationToken);
        return Ok(ApiResponse<LoginResponse>.Ok(result, "Lam moi phien dang nhap thanh cong."));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<ActionResult<ApiResponse<LogoutResponse>>> LogoutAsync(CancellationToken cancellationToken)
    {
        await authBusiness.LogoutAsync(cancellationToken);
        return Ok(ApiResponse<LogoutResponse>.Ok(new LogoutResponse(true), "Da dang xuat va thu hoi phien dang nhap."));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<CurrentUserResponse>>> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        var result = await authBusiness.GetCurrentUserAsync(cancellationToken);
        return Ok(ApiResponse<CurrentUserResponse>.Ok(result));
    }
}
