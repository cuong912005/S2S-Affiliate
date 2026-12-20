using S2S.Contracts.Reports;
using S2S.Core.Business.Contexts;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Reports;

public static class RevenueGridPolicy
{
    public static RevenueGridRequest ValidateAndScope(RevenueGridRequest request, IUserContext actor)
    {
        var permission = actor.Role switch
        {
            "Admin" => Permissions.Reports.Admin,
            "Advertiser" => Permissions.Reports.Advertiser,
            "Publisher" => Permissions.Reports.Publisher,
            _ => null
        };
        if (permission is null || !actor.UserId.HasValue || !actor.Permissions.Contains(permission))
            throw new DomainException("report_forbidden", "Khong co quyen xem bao cao.", 403);
        if (request.Range is null || request.Range.ToDate < request.Range.FromDate || request.Range.ToDate == DateOnly.MaxValue)
            throw new DomainException("invalid_report_range", "Khoang ngay bao cao khong hop le.");
        if (request.GroupBy is not ("campaign" or "publisher" or "advertiser" or "campaign-publisher" or "order" or "product" or "line")
            || request.PageIndex < 1 || request.PageSize is < 1 or > 200
            || request.Status is < 1 or > 8)
            throw new DomainException("invalid_report_grid", "Cau hinh bao cao khong hop le.");
        var scoped = actor.Role switch
        {
            "Publisher" => request.Range with { PublisherId = actor.UserId },
            "Advertiser" => request.Range with { AdvertiserId = actor.UserId },
            _ => request.Range
        };
        return request with { Range = scoped };
    }
}
