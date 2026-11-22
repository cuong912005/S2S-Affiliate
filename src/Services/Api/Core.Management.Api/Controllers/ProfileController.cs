using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Users;
using S2S.Core.Business.Interfaces;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/profile")]
public sealed class ProfileController(IUserBusiness userBusiness) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<UserProfileView>>> GetAsync(CancellationToken cancellationToken) =>
        Ok(ApiResponse<UserProfileView>.Ok(await userBusiness.GetMyProfileAsync(cancellationToken)));

    [HttpPut]
    public async Task<ActionResult<ApiResponse<object?>>> UpdateAsync([FromBody] UpdateUserProfileRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.UpdateMyProfileAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat ho so thanh cong."));
    }

    [HttpGet("settings")]
    public async Task<ActionResult<ApiResponse<UserSettingsView>>> GetSettingsAsync(CancellationToken cancellationToken) =>
        Ok(ApiResponse<UserSettingsView>.Ok(await userBusiness.GetMySettingsAsync(cancellationToken)));

    [HttpPut("settings")]
    public async Task<ActionResult<ApiResponse<object?>>> UpdateSettingsAsync([FromBody] UpdateUserSettingsRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.UpdateMySettingsAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat cai dat thanh cong."));
    }

    [HttpPost("change-password")]
    // Thông báo đăng nhập lại vì đổi mật khẩu làm mất hiệu lực thông tin phiên hiện tại.
    public async Task<ActionResult<ApiResponse<object?>>> ChangePasswordAsync([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.ChangeMyPasswordAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Doi mat khau thanh cong. Vui long dang nhap lai."));
    }
}
