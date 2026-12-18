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
    // Đọc hồ sơ của người dùng đang đăng nhập.
    [HttpGet]
    public async Task<ActionResult<ApiResponse<UserProfileView>>> GetAsync(CancellationToken cancellationToken) =>
        Ok(ApiResponse<UserProfileView>.Ok(await userBusiness.GetMyProfileAsync(cancellationToken)));

    // Cập nhật hồ sơ của người dùng đang đăng nhập.
    [HttpPut]
    public async Task<ActionResult<ApiResponse<object?>>> UpdateAsync([FromBody] UpdateUserProfileRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.UpdateMyProfileAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat ho so thanh cong."));
    }

    // Đọc tùy chọn cá nhân đã lưu.
    [HttpGet("settings")]
    public async Task<ActionResult<ApiResponse<UserSettingsView>>> GetSettingsAsync(CancellationToken cancellationToken) =>
        Ok(ApiResponse<UserSettingsView>.Ok(await userBusiness.GetMySettingsAsync(cancellationToken)));

    // Cập nhật tùy chọn cá nhân của người dùng.
    [HttpPut("settings")]
    public async Task<ActionResult<ApiResponse<object?>>> UpdateSettingsAsync([FromBody] UpdateUserSettingsRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.UpdateMySettingsAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat cai dat thanh cong."));
    }

    // Thông báo đăng nhập lại vì đổi mật khẩu làm mất hiệu lực thông tin phiên hiện tại.
    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResponse<object?>>> ChangePasswordAsync([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await userBusiness.ChangeMyPasswordAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Doi mat khau thanh cong. Vui long dang nhap lai."));
    }
}
