using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Invoices;
using S2S.Core.Business.Interfaces;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/invoices")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Publisher))]
[AuthorizePermission(Permissions.Invoices.Read)]
public sealed class InvoicesController(IInvoiceBusiness invoiceBusiness) : ControllerBase
{
    // Đọc chi tiết hóa đơn được phép xem.
    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<InvoiceView>>> GetByIdAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await invoiceBusiness.GetAsync(id, cancellationToken);

        if (result is null)
        {
            return NotFound(ApiResponse<InvoiceView>.Fail("not_found", "Khong tim thay hoa don."));
        }

        return Ok(ApiResponse<InvoiceView>.Ok(result));
    }

    // Tìm kiếm và phân trang hóa đơn.
    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<InvoiceView>>>> SearchAsync(
        [FromBody] QueryFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await invoiceBusiness.GetPagedAsync(filter, cancellationToken);
        return Ok(ApiResponse<PagedResult<InvoiceView>>.Ok(result));
    }

    // Đọc các dòng hoa hồng của hóa đơn.
    [HttpGet("{id}/lines")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<InvoiceLineView>>>> GetLinesAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await invoiceBusiness.GetLinesAsync(id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<InvoiceLineView>>.Ok(result));
    }

    // Lập hóa đơn cho nhà xuất bản theo kỳ và tiền tệ.
    [HttpPost("generate")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Invoices.Generate)]
    public async Task<ActionResult<ApiResponse<IdResponse<Guid>>>> GenerateAsync(
        [FromBody] GenerateInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        var id = await invoiceBusiness.GenerateAsync(request, cancellationToken);
        return Ok(ApiResponse<IdResponse<Guid>>.Ok(new IdResponse<Guid>(id), "Tao hoa don thanh cong."));
    }

    // Phát hành hóa đơn nháp đủ điều kiện.
    [HttpPost("{id}/issue")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Invoices.Issue)]
    public async Task<ActionResult<ApiResponse<object?>>> IssueAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        await invoiceBusiness.IssueAsync(id, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Phat hanh hoa don thanh cong."));
    }

    // Yêu cầu riêng quyền trả tiền vì thao tác này chốt công nợ của các đơn trong hóa đơn.
    [HttpPost("{id}/mark-paid")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Invoices.MarkPaid)]
    public async Task<ActionResult<ApiResponse<object?>>> MarkPaidAsync(
        [FromRoute] Guid id,
        [FromBody] MarkInvoicePaidRequest request,
        CancellationToken cancellationToken)
    {
        await invoiceBusiness.MarkPaidAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Ghi nhan thanh toan thanh cong."));
    }

    // Hủy hóa đơn và giải phóng các đơn đã giữ chỗ.
    [HttpPost("{id}/cancel")]
    [AuthorizeRole(nameof(SystemRole.Admin))]
    [AuthorizePermission(Permissions.Invoices.Cancel)]
    public async Task<ActionResult<ApiResponse<object?>>> CancelAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        await invoiceBusiness.CancelAsync(id, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Huy hoa don thanh cong."));
    }

    // Trả hóa đơn và các dòng chi tiết dưới dạng JSON.
    [HttpGet("{id}/download")]
    public async Task<ActionResult<ApiResponse<object>>> DownloadAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var invoice = await invoiceBusiness.GetAsync(id, cancellationToken);

        if (invoice is null)
        {
            return NotFound(ApiResponse<object>.Fail("not_found", "Khong tim thay hoa don."));
        }

        var lines = await invoiceBusiness.GetLinesAsync(id, cancellationToken);
        return Ok(ApiResponse<object>.Ok(new { invoice, lines }));
    }
}
