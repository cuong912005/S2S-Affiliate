using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Users;
using S2S.Core.Business.Controllers;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Users;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[Route("api/v1/users")]
[AuthorizeRole(nameof(SystemRole.Admin))]
[AuthorizePermission(Permissions.Users.Read)]
public sealed class UsersController
    : BaseRestController<UserEntity, Guid, CreateUserRequest, UpdateUserRequest, UserView, IUserBusiness>
{
    private readonly IUserBusiness _userBusiness;

    // Xóa mềm tài khoản theo phiên bản được gửi.
    [HttpDelete("{id}")]
    [AuthorizePermission(Permissions.Users.Delete)]
    public Task<ActionResult<ApiResponse<object?>>> DeleteAsync(Guid id, [FromQuery] string? rowVersion, CancellationToken cancellationToken) =>
        DeleteCoreAsync(id, rowVersion, cancellationToken);

    public UsersController(IUserBusiness userBusiness)
        : base(userBusiness)
    {
        _userBusiness = userBusiness;
    }

    // Tạo tài khoản người dùng mới.
    [HttpPost]
    [AuthorizePermission(Permissions.Users.Create)]
    public override Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(
        [FromBody] CreateUserRequest dto,
        CancellationToken cancellationToken)
    {
        return base.CreateAsync(dto, cancellationToken);
    }

    // Cập nhật thông tin tài khoản.
    [HttpPut("{id}")]
    [AuthorizePermission(Permissions.Users.Update)]
    public override Task<ActionResult<ApiResponse<object?>>> UpdateAsync(
        [FromRoute] Guid id,
        [FromBody] UpdateUserRequest dto,
        CancellationToken cancellationToken)
    {
        return base.UpdateAsync(id, dto, cancellationToken);
    }

    // Đổi vai trò qua lệnh riêng để đồng thời cập nhật quyền và thu hồi phiên cũ.
    [HttpPost("{id}/change-role")]
    [AuthorizePermission(Permissions.Users.ChangeRole)]
    public async Task<ActionResult<ApiResponse<object?>>> ChangeRoleAsync(
        [FromRoute] Guid id,
        [FromBody] UpdateUserRolesRequest request,
        CancellationToken cancellationToken)
    {
        await _userBusiness.ChangeRoleAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat vai tro thanh cong."));
    }

    // Khóa tài khoản tạm thời.
    [HttpPost("{id}/lock")]
    [AuthorizePermission(Permissions.Users.Lock)]
    public async Task<ActionResult<ApiResponse<object?>>> LockAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _userBusiness.LockAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Khoa tai khoan thanh cong."));
    }

    // Mở khóa tài khoản người dùng.
    [HttpPost("{id}/unlock")]
    [AuthorizePermission(Permissions.Users.Lock)]
    public async Task<ActionResult<ApiResponse<object?>>> UnlockAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _userBusiness.UnlockAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Mo khoa tai khoan thanh cong."));
    }
}
