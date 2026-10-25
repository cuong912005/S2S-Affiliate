using Microsoft.AspNetCore.Authorization;

namespace S2S.Security.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class AuthorizePermissionAttribute : AuthorizeAttribute
{
    public string Permission { get; }

    public AuthorizePermissionAttribute(string permission)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        Permission = permission;
        Policy = PermissionPolicyProvider.PolicyName(permission);
    }
}
