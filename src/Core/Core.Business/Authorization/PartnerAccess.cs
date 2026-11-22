using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using S2S.Core.Business.Contexts;
using S2S.Security.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;

namespace S2S.Core.Business.Authorization;

public sealed class PartnerAccess(IAuthorizationService authorization, IHttpContextAccessor http, IUserContext user)
{
    public SystemRole Role => Enum.TryParse<SystemRole>(user.Role, out var role) && Enum.IsDefined(role)
        ? role : throw new DomainException("forbidden", "Vai tro khong hop le.", 403);

    public Guid UserId => user.UserId is { } id && id != Guid.Empty
        ? id : throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.", 401);

    public void RequireRole(SystemRole role)
    {
        _ = UserId;
        if (Role != role) throw new DomainException("forbidden", "Khong co quyen thuc hien thao tac.", 403);
    }

    // Luôn ghép điều kiện chủ sở hữu vào bộ lọc để client không mở rộng phạm vi dữ liệu.
    public QueryFilter Scope(QueryFilter filter, string field, SystemRole ownerRole)
    {
        if (Role == SystemRole.Admin) return filter;
        if (Role != ownerRole) throw new DomainException("forbidden", "Khong co quyen truy cap.", 403);
        return filter with
        {
            Conditions = filter.Conditions.Concat([new FilterCondition(field, FilterOperator.Equal, UserId)]).ToArray()
        };
    }

    // Trả cùng lỗi không tìm thấy để không tiết lộ tài nguyên của đối tác khác.
    public async Task EnsureOwnerAsync(Guid ownerId, SystemRole ownerRole, string errorCode)
    {
        var principal = http.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var result = await authorization.AuthorizeAsync(principal, new OwnedResource(ownerId, ownerRole), ResourceOwnerHandler.PolicyName);
        if (!result.Succeeded) throw DomainException.NotFound(errorCode, "Khong tim thay du lieu.");
    }
}
