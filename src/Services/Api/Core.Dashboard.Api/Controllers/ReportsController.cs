using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Reports;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Reports;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Dashboard.Api.Controllers;

[ApiController]
[Route("api/v1/reports")]
public sealed class ReportsController(IReportBusiness reportBusiness, ReportCsvExportBusiness exports) : ControllerBase
{
    [HttpGet("admin/overview")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Reports.Admin)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdminOverviewAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return MetricAsync("admin:overview", new ReportRangeRequest(fromDate, toDate), cancellationToken);
    }

    [HttpGet("admin/fraud")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Reports.Admin)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdminFraudAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return MetricAsync("admin:fraud", new ReportRangeRequest(fromDate, toDate), cancellationToken);
    }

    [HttpGet("admin/revenue")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Reports.Admin)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdminRevenueAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return MetricAsync("admin:revenue", new ReportRangeRequest(fromDate, toDate), cancellationToken);
    }

    [HttpGet("admin/audit-summary")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Reports.Admin)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdminAuditSummaryAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return MetricAsync("admin:audit-summary", new ReportRangeRequest(fromDate, toDate), cancellationToken);
    }

    [HttpGet("advertiser/campaign-performance")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
    [AuthorizePermission(Permissions.Reports.Advertiser)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReportBreakdownView>>>> GetAdvertiserCampaignPerformanceAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        CancellationToken cancellationToken)
    {
        var result = await reportBusiness.GetCampaignBreakdownAsync(new ReportRangeRequest(fromDate, toDate, campaignId), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ReportBreakdownView>>.Ok(result));
    }

    [HttpGet("advertiser/conversions")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
    [AuthorizePermission(Permissions.Reports.Advertiser)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdvertiserConversionsAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        CancellationToken cancellationToken)
    {
        return MetricAsync("advertiser:conversions", new ReportRangeRequest(fromDate, toDate, campaignId), cancellationToken);
    }

    [HttpGet("advertiser/products")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
    [AuthorizePermission(Permissions.Reports.Advertiser)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProductPerformanceView>>>> GetAdvertiserProductsAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        [FromQuery] Guid? productId,
        [FromQuery] string? category,
        CancellationToken cancellationToken)
    {
        var range = new ReportRangeRequest(fromDate, toDate, campaignId, ProductId: productId, ProductCategory: category);
        var result = await reportBusiness.GetProductPerformanceAsync(range, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ProductPerformanceView>>.Ok(result));
    }

    [HttpGet("advertiser/product-categories")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
    [AuthorizePermission(Permissions.Reports.Advertiser)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ProductCategoryPerformanceView>>>> GetAdvertiserProductCategoriesAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        CancellationToken cancellationToken)
    {
        var result = await reportBusiness.GetProductCategoryPerformanceAsync(
            new ReportRangeRequest(fromDate, toDate, campaignId), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ProductCategoryPerformanceView>>.Ok(result));
    }

    [HttpGet("advertiser/reconciliation")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
    [AuthorizePermission(Permissions.Reports.Advertiser)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetAdvertiserReconciliationAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        CancellationToken cancellationToken)
    {
        return MetricAsync("advertiser:reconciliation", new ReportRangeRequest(fromDate, toDate, campaignId), cancellationToken);
    }

    [HttpGet("publisher/performance")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Publisher)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetPublisherPerformanceAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        [FromQuery] Guid? campaignId,
        CancellationToken cancellationToken)
    {
        return MetricAsync("publisher:performance", new ReportRangeRequest(fromDate, toDate, campaignId), cancellationToken);
    }

    [HttpGet("publisher/earnings")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Publisher)]
    public Task<ActionResult<ApiResponse<ReportMetricView>>> GetPublisherEarningsAsync(
        [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate,
        CancellationToken cancellationToken)
    {
        return MetricAsync("publisher:earnings", new ReportRangeRequest(fromDate, toDate), cancellationToken);
    }

    [HttpPost("export")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Export)]
    // Trả tác vụ để việc xuất nhiều dòng tiếp tục ở worker mà không giữ request HTTP.
    public async Task<ActionResult<ApiResponse<ExportTaskView>>> ExportAsync(
        [FromBody] ExportReportRequest request,
        CancellationToken cancellationToken)
    {
        var result = await reportBusiness.CreateExportTaskAsync(request, cancellationToken);
        return Ok(ApiResponse<ExportTaskView>.Ok(result, "Tao task xuat bao cao thanh cong."));
    }

    [HttpGet("export-tasks/{taskId}")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Export)]
    public async Task<ActionResult<ApiResponse<ExportTaskView>>> GetExportTaskAsync(
        [FromRoute] Guid taskId,
        CancellationToken cancellationToken)
    {
        var result = await reportBusiness.GetExportTaskAsync(taskId, cancellationToken);

        if (result is null)
        {
            return NotFound(ApiResponse<ExportTaskView>.Fail("not_found", "Khong tim thay task xuat bao cao."));
        }

        return Ok(ApiResponse<ExportTaskView>.Ok(result));
    }

    [HttpGet("export-tasks/{taskId:guid}/download")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Export)]
    // Tải qua nghiệp vụ để kiểm lại quyền và hạn tệp thay vì trả URL kho lưu trữ trực tiếp.
    public async Task<IActionResult> DownloadAsync(Guid taskId, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var file = await exports.DownloadAsync(taskId, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName, enableRangeProcessing: false);
    }

    [HttpPost("export-tasks/{taskId:guid}/retry")]
    [AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
    [AuthorizePermission(Permissions.Reports.Export)]
    public async Task<ActionResult<ApiResponse<ExportTaskView>>> RetryAsync(Guid taskId, CancellationToken cancellationToken) =>
        Ok(ApiResponse<ExportTaskView>.Ok(await exports.RetryAsync(taskId, cancellationToken)));

    private async Task<ActionResult<ApiResponse<ReportMetricView>>> MetricAsync(
        string scope,
        ReportRangeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await reportBusiness.GetMetricAsync(scope, request, cancellationToken);
        return Ok(ApiResponse<ReportMetricView>.Ok(result));
    }
}
