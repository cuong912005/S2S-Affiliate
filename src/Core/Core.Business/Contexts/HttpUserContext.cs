using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using S2S.Infrastructure.Middleware;

namespace S2S.Core.Business.Contexts;

public sealed class HttpUserContext(IHttpContextAccessor httpContextAccessor) : IUserContext
{
    private HttpContext? HttpContext => httpContextAccessor.HttpContext;

    // Chấp nhận cả hai tên claim vì JWT có thể được ánh xạ bởi middleware xác thực.
    public Guid? UserId
    {
        get
        {
            var value = HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? HttpContext?.User.FindFirstValue("sub");

            return Guid.TryParse(value, out var userId) ? userId : null;
        }
    }

    public string? Email => HttpContext?.User.FindFirstValue(ClaimTypes.Email);

    public string Role => HttpContext?.User.FindFirstValue(ClaimTypes.Role) ?? "System";

    public IReadOnlySet<string> Permissions
    {
        get
        {
            var values = HttpContext?.User.FindAll("permission").Select(claim => claim.Value) ?? [];
            return values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    public string? IpAddress => HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => HttpContext?.Request.Headers.UserAgent.ToString();

    public string CorrelationId
    {
        get
        {
            var value = HttpContext?.Items.TryGetValue(CorrelationIdMiddleware.ItemName, out var item) == true
                ? item?.ToString()
                : null;

            return string.IsNullOrWhiteSpace(value) ? Guid.NewGuid().ToString("N") : value;
        }
    }
}
