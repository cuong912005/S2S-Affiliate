using S2S.Core.Business.Contexts;
using S2S.Contracts.Reports;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Exceptions;
using S2S.Infrastructure.Exports;

namespace S2S.Core.Business.Reports;

public static class ReportExportPolicy
{
    private static readonly IReadOnlyDictionary<string, string> Reports = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["admin:overview"] = Permissions.Reports.Admin, ["admin:fraud"] = Permissions.Reports.Admin,
        ["admin:revenue"] = Permissions.Reports.Admin, ["admin:audit-summary"] = Permissions.Reports.Admin,
        ["advertiser:campaign-performance"] = Permissions.Reports.Advertiser,
        ["advertiser:conversions"] = Permissions.Reports.Advertiser,
        ["advertiser:products"] = Permissions.Reports.Advertiser,
        ["advertiser:product-categories"] = Permissions.Reports.Advertiser,
        ["advertiser:reconciliation"] = Permissions.Reports.Advertiser,
        ["publisher:performance"] = Permissions.Reports.Publisher,
        ["publisher:earnings"] = Permissions.Reports.Publisher,
        ["admin:revenue-grid"] = Permissions.Reports.Admin,
        ["advertiser:revenue-grid"] = Permissions.Reports.Advertiser,
        ["publisher:revenue-grid"] = Permissions.Reports.Publisher
    };

    public static string Authorize(string reportType, IUserContext actor)
    {
        // Tác vụ cũ dùng dấu gạch ngang trước tên báo cáo. Tác vụ mới dùng dấu hai chấm như trên giao diện.
        var canonical = reportType.StartsWith("publisher-", StringComparison.Ordinal)
            ? "publisher:" + reportType[10..] : reportType;
        if (!actor.UserId.HasValue || !Reports.TryGetValue(canonical, out var permission))
            throw new DomainException("unsupported_report_type", "Loai bao cao khong duoc ho tro.");
        var rolePrefix = actor.Role.ToLowerInvariant() + ":";
        if (!actor.Permissions.Contains(Permissions.Reports.Export) || !actor.Permissions.Contains(permission)
            || (actor.Role != "Admin" && !canonical.StartsWith(rolePrefix, StringComparison.Ordinal)))
            throw new DomainException("report_export_forbidden", "Khong co quyen xuat bao cao nay.", 403);
        return canonical;
    }

    // Ép bộ lọc theo danh tính thực để tác vụ nền không xuất dữ liệu ngoài quyền của người yêu cầu.
    public static ExportReportRequest ValidateAndScope(ExportReportRequest request, IUserContext actor)
    {
        var type = Authorize(request.ReportType, actor);
        var format = TabularExport.NormalizeFormat(request.Format);
        if (request.Range is null || request.Range.ToDate < request.Range.FromDate || request.Range.ToDate == DateOnly.MaxValue)
            throw new DomainException("invalid_report_range", "Khoang ngay bao cao khong hop le.");
        if (type.EndsWith(":revenue-grid", StringComparison.Ordinal))
        {
            if (request.Grid is null)
                throw new DomainException("invalid_report_grid", "Thieu cau hinh bao cao.");
            var grid = RevenueGridPolicy.ValidateAndScope(request.Grid with { Range = request.Range }, actor);
            return request with { ReportType = type, Format = format, Range = grid.Range, Grid = grid };
        }
        var scoped = actor.Role switch
        {
            "Publisher" => request.Range with { PublisherId = actor.UserId, AdvertiserId = null },
            "Advertiser" => request.Range with { AdvertiserId = actor.UserId },
            _ => request.Range
        };
        return request with { ReportType = type, Format = format, Range = scoped, Grid = null };
    }
}
