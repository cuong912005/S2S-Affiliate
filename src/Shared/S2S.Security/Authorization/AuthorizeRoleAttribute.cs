using Microsoft.AspNetCore.Authorization;

namespace S2S.Security.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class AuthorizeRoleAttribute : AuthorizeAttribute
{
    // Danh sách vai trò được hiểu theo lựa chọn bất kỳ, kết hợp với policy quyền trên endpoint.
    public AuthorizeRoleAttribute(params string[] roles)
    {
        Roles = string.Join(",", roles);
    }
}
