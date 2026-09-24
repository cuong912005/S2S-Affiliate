using S2S.Contracts.Reports;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public interface IReportRepository
{
    Task<ReportMetricView> GetMetricAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportBreakdownView>> GetPublisherBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductPerformanceView>> GetProductPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductCategoryPerformanceView>> GetProductCategoryPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);
}
