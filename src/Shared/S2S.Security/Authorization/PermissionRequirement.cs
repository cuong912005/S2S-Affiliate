using Microsoft.AspNetCore.Authorization;

namespace S2S.Security.Authorization;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    // Quyền phải có trong claim đã xác thực để thay đổi vai trò không tự bỏ qua quyền chi tiết.
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        // Mọi vai trò đều phải có claim quyền tương ứng, kể cả Admin.
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.HasClaim("permission", requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
