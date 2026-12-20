using S2S.Contracts.Reports;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Business.Reports;
using S2S.Infrastructure.Redis;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class ReportBusiness(
    IReportRepository reportRepository,
    RevenueGridRepository revenueGrid,
    ReportCsvExportBusiness exports,
    IUserContext userContext,
    IEnumerable<IRedisCacheService> redisCacheServices) : IReportBusiness
{
    private readonly IRedisCacheService? _redisCacheService = redisCacheServices.FirstOrDefault();

    public Task<RevenueGridView> GetRevenueGridAsync(RevenueGridRequest request, CancellationToken cancellationToken = default)
        => revenueGrid.GetAsync(RevenueGridPolicy.ValidateAndScope(request, userContext), cancellationToken);

    // Lấy số liệu tổng hợp theo kỳ báo cáo.
    public async Task<ReportMetricView> GetMetricAsync(string reportScope, ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        var scopedRequest = ApplyRoleScope(request);
        var cacheKey = BuildMetricCacheKey(reportScope, scopedRequest);

        if (_redisCacheService is not null)
        {
            var cached = await _redisCacheService.GetAsync<ReportMetricView>(cacheKey, cancellationToken);

            if (cached is not null)
            {
                return cached;
            }
        }

        var metric = await reportRepository.GetMetricAsync(scopedRequest, cancellationToken);

        if (_redisCacheService is not null)
        {
            await _redisCacheService.SetAsync(cacheKey, metric, TimeSpan.FromMinutes(5), cancellationToken);
        }

        return metric;
    }

    // Lấy số liệu hiệu suất theo chiến dịch.
    public Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetCampaignBreakdownAsync(ApplyRoleScope(request), cancellationToken);
    }

    public Task<IReadOnlyList<ReportBreakdownView>> GetPublisherBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetPublisherBreakdownAsync(ApplyRoleScope(request), cancellationToken);
    }

    // Lấy số liệu hiệu suất theo sản phẩm.
    public Task<IReadOnlyList<ProductPerformanceView>> GetProductPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetProductPerformanceAsync(ApplyRoleScope(request), cancellationToken);
    }

    // Lấy số liệu hiệu suất theo nhóm sản phẩm.
    public Task<IReadOnlyList<ProductCategoryPerformanceView>> GetProductCategoryPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRange(request);
        return reportRepository.GetProductCategoryPerformanceAsync(ApplyRoleScope(request), cancellationToken);
    }

    public Task<ExportTaskView> CreateExportTaskAsync(ExportReportRequest request, CancellationToken cancellationToken = default) => exports.CreateAsync(request, cancellationToken);

    public Task<ExportTaskView?> GetExportTaskAsync(Guid taskId, CancellationToken cancellationToken = default) => exports.GetAsync(taskId, cancellationToken);

    // Phạm vi báo cáo phải do server gắn theo vai trò, không dựa vào mã đối tác từ client.
    private ReportRangeRequest ApplyRoleScope(ReportRangeRequest request)
    {
        if (!Enum.TryParse<SystemRole>(userContext.Role, true, out var role) || !userContext.UserId.HasValue)
        {
            return request;
        }

        if (role == SystemRole.Publisher)
        {
            return request with { PublisherId = userContext.UserId.Value };
        }

        if (role == SystemRole.Advertiser)
        {
            return request with { AdvertiserId = userContext.UserId.Value };
        }

        return request;
    }

    private static void ValidateRange(ReportRangeRequest request)
    {
        if (request.ToDate < request.FromDate)
        {
            throw new DomainException("invalid_report_range", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        }
    }

    // Đưa đủ chiều lọc vào khóa để cache không trả nhầm số liệu giữa các phạm vi báo cáo.
    private static string BuildMetricCacheKey(string scope, ReportRangeRequest request)
    {
        return $"report:summary:{scope}:{request.CampaignId}:{request.PublisherId}:{request.AdvertiserId}:{request.ProductId}:{request.ProductCategory}:{request.FromDate:yyyyMMdd}:{request.ToDate:yyyyMMdd}";
    }

}
