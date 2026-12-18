using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Interfaces;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/reconciliations")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission(Permissions.Reconciliations.Read)]
public sealed class ReconciliationsController(IReconciliationBusiness reconciliationBusiness) : ControllerBase
{
    // Đọc chi tiết một phiên đối soát.
    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<ReconciliationView>>> GetByIdAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.GetAsync(id, cancellationToken);

        if (result is null)
        {
            return NotFound(ApiResponse<ReconciliationView>.Fail("not_found", "Khong tim thay doi soat."));
        }

        return Ok(ApiResponse<ReconciliationView>.Ok(result));
    }

    // Tìm kiếm và phân trang các phiên đối soát.
    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationView>>>> SearchAsync(
        [FromBody] QueryFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.GetPagedAsync(filter, cancellationToken);
        return Ok(ApiResponse<PagedResult<ReconciliationView>>.Ok(result));
    }

    // Tạo phiên đối soát và trả URL tải tệp lên.
    [HttpPost]
    [AuthorizePermission(Permissions.Reconciliations.Upload)]
    public async Task<ActionResult<ApiResponse<object>>> CreateAsync(
        [FromBody] PrepareReconciliationUploadRequest request,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.PrepareUploadAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<object>.Ok(new { reconciliationId = result.Id, uploadUrl = result.UploadUrl, stage = ReconciliationStage.UploadPending }));
    }

    // Chuẩn bị phiên và URL nhận tệp đối soát.
    [HttpPost("prepare-upload")]
    [AuthorizePermission(Permissions.Reconciliations.Upload)]
    public async Task<ActionResult<ApiResponse<object>>> PrepareUploadAsync([FromBody] PrepareReconciliationUploadRequest request, CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.PrepareUploadAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<object>.Ok(new { reconciliationId = result.Id, uploadUrl = result.UploadUrl, stage = ReconciliationStage.UploadPending }));
    }

    // Chuyển stream trực tiếp để request không cần nạp toàn bộ tệp vào bộ nhớ controller.
    [HttpPut("{id}/file")]
    [AuthorizePermission(Permissions.Reconciliations.Upload)]
    [RequestSizeLimit(100 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<object?>>> UploadFileAsync([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        await reconciliationBusiness.UploadFileAsync(id, Request.Body, Request.ContentType, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Tai file thanh cong."));
    }

    // Xác nhận tệp đối soát đã được tải lên.
    [HttpPost("{id}/upload-complete")]
    [AuthorizePermission(Permissions.Reconciliations.Upload)]
    public async Task<ActionResult<ApiResponse<object?>>> CompleteUploadAsync(Guid id, [FromBody] UploadCompleteRequest request, CancellationToken cancellationToken)
    { await reconciliationBusiness.CompleteUploadAsync(id, request, cancellationToken); return Ok(ApiResponse<object?>.Ok(null, "Da xac nhan file.")); }

    // HTTP 202 kèm URL trạng thái cho phép client theo dõi công việc đọc tệp chạy nền.
    [HttpPost("{id}/read")]
    [AuthorizePermission(Permissions.Reconciliations.ReadFile)]
    public async Task<ActionResult<ApiResponse<ReconciliationJobResponse>>> ReadAsync(Guid id, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.ReadAsync(id, cancellationToken); return Accepted($"/api/v1/reconciliations/{id}/status", ApiResponse<ReconciliationJobResponse>.Ok(result, "File da duoc tiep nhan va dang cho doc du lieu.")); }

    // Đọc trạng thái và tiến độ xử lý phiên đối soát.
    [HttpGet("{id}/status")]
    public async Task<ActionResult<ApiResponse<ReconciliationStatusView>>> StatusAsync(Guid id, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.GetStatusAsync(id, cancellationToken); return result is null ? NotFound(ApiResponse<ReconciliationStatusView>.Fail("not_found", "Khong tim thay doi soat.")) : Ok(ApiResponse<ReconciliationStatusView>.Ok(result)); }

    // Xếp tác vụ so sánh dữ liệu đối soát.
    [HttpPost("{id}/compare")]
    [AuthorizePermission(Permissions.Reconciliations.Compare)]
    public async Task<ActionResult<ApiResponse<ReconciliationJobResponse>>> CompareAsync(Guid id, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.CompareAsync(id, cancellationToken); return Accepted($"/api/v1/reconciliations/{id}/status", ApiResponse<ReconciliationJobResponse>.Ok(result, "Da xep hang doi soat.")); }

    // Tải tệp kết quả đối soát theo định dạng yêu cầu.
    [HttpGet("{id}/result/download")]
    [AuthorizePermission(Permissions.Reconciliations.Download)]
    public async Task<IActionResult> DownloadResultAsync(Guid id, CancellationToken cancellationToken, [FromQuery] string format = "xlsx")
    { var result = await reconciliationBusiness.OpenResultAsync(id, format, cancellationToken); return File(result.Content, result.ContentType, result.FileName); }

    // Liệt kê các dòng kết quả đối soát của phiên.
    [HttpGet("{id}/items")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReconciliationItemView>>>> GetItemsAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.GetItemsAsync(id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ReconciliationItemView>>.Ok(result));
    }

    // Tìm kiếm và phân trang các dòng kết quả đối soát.
    [HttpPost("{id}/items/search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationItemDetailView>>>> SearchItemsAsync(Guid id, [FromBody] QueryFilter filter, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.GetItemsAsync(id, filter, cancellationToken); return Ok(ApiResponse<PagedResult<ReconciliationItemDetailView>>.Ok(result)); }

    // Đọc trước các dòng đã chuẩn hóa từ tệp đối soát.
    [HttpPost("{id}/preview/search")]
    [AuthorizePermission(Permissions.Reconciliations.ReadFile)]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationImportRowView>>>> PreviewAsync(Guid id, [FromBody] QueryFilter filter, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.GetPreviewAsync(id, filter, cancellationToken); return Ok(ApiResponse<PagedResult<ReconciliationImportRowView>>.Ok(result)); }

    // Đọc số liệu tổng hợp kết quả của phiên đối soát.
    [HttpGet("{id}/result")]
    public async Task<ActionResult<ApiResponse<ReconciliationResultView>>> ResultAsync(Guid id, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.GetResultAsync(id, cancellationToken); return Ok(ApiResponse<ReconciliationResultView>.Ok(result)); }

    // Chạy lại bước xử lý đối soát đã thất bại.
    [HttpPost("{id}/retry")]
    [AuthorizePermission(Permissions.Reconciliations.Retry)]
    public async Task<ActionResult<ApiResponse<ReconciliationJobResponse>>> RetryAsync(Guid id, [FromBody] RetryReconciliationRequest request, CancellationToken cancellationToken)
    { var result = await reconciliationBusiness.RetryAsync(id, request, cancellationToken); return Accepted(result.StatusUrl, ApiResponse<ReconciliationJobResponse>.Ok(result, "Da xep hang xu ly lai.")); }

    // Hủy tác vụ của phiên đối soát.
    [HttpPost("{id}/cancel")]
    [AuthorizePermission(Permissions.Reconciliations.Cancel)]
    public async Task<ActionResult<ApiResponse<object?>>> CancelAsync(Guid id, CancellationToken cancellationToken)
    { await reconciliationBusiness.CancelAsync(id, cancellationToken); return Ok(ApiResponse<object?>.Ok(null, "Da huy phien doi soat.")); }
}
