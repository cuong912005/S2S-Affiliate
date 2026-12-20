using S2S.Contracts.Reports;

namespace S2S.Core.Business.Interfaces;

// Xuất báo cáo trả về tác vụ để truy vấn lớn không giữ kết nối HTTP đến khi hoàn tất.
public interface IReportBusiness
{
    Task<RevenueGridView> GetRevenueGridAsync(RevenueGridRequest request, CancellationToken cancellationToken = default);

    Task<ReportMetricView> GetMetricAsync(string reportScope, ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportBreakdownView>> GetPublisherBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductPerformanceView>> GetProductPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductCategoryPerformanceView>> GetProductCategoryPerformanceAsync(ReportRangeRequest request, CancellationToken cancellationToken = default);

    Task<ExportTaskView> CreateExportTaskAsync(ExportReportRequest request, CancellationToken cancellationToken = default);

    Task<ExportTaskView?> GetExportTaskAsync(Guid taskId, CancellationToken cancellationToken = default);
}
