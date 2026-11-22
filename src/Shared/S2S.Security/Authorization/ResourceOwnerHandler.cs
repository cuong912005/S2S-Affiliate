using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Security.Authorization;

public sealed record OwnedResource(Guid OwnerId, SystemRole OwnerRole);
public sealed record ResourceOwnerRequirement : IAuthorizationRequirement;

public sealed class ResourceOwnerHandler : AuthorizationHandler<ResourceOwnerRequirement, OwnedResource>
{
    public const string PolicyName = "ResourceOwnerOrAdmin";

    // So cả vai trò và mã chủ sở hữu vì cùng user ID không thay thế được điều kiện vai trò tài nguyên.
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, ResourceOwnerRequirement requirement, OwnedResource resource)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub"), out var userId)
            && userId != Guid.Empty
            && (context.User.IsInRole(nameof(SystemRole.Admin))
                || (context.User.IsInRole(resource.OwnerRole.ToString()) && userId == resource.OwnerId)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
