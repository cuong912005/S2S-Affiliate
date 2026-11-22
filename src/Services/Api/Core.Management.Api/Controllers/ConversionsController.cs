using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Conversions;
using S2S.Core.Business.Interfaces;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/conversions")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission(Permissions.Conversions.Read)]
public sealed class ConversionsController(IConversionBusiness conversionBusiness) : ControllerBase
{
    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<ConversionView>>> GetByIdAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await conversionBusiness.GetAsync(id, cancellationToken);

        if (result is null)
        {
            return NotFound(ApiResponse<ConversionView>.Fail("not_found", "Khong tim thay conversion."));
        }

        return Ok(ApiResponse<ConversionView>.Ok(result));
    }

    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ConversionView>>>> SearchAsync(
        [FromBody] QueryFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await conversionBusiness.GetPagedAsync(filter, cancellationToken);
        return Ok(ApiResponse<PagedResult<ConversionView>>.Ok(result));
    }

    [HttpPost("{id}/approve")]
    [AuthorizePermission(Permissions.Conversions.Approve)]
    public async Task<ActionResult<ApiResponse<object?>>> ApproveAsync(
        [FromRoute] Guid id,
        [FromBody] ApproveConversionRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.ApproveAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Duyet conversion thanh cong."));
    }

    [HttpPost("{id}/reject")]
    [AuthorizePermission(Permissions.Conversions.Reject)]
    public async Task<ActionResult<ApiResponse<object?>>> RejectAsync(
        [FromRoute] Guid id,
        [FromBody] RejectConversionRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.RejectAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Tu choi conversion thanh cong."));
    }

    [HttpPost("{id}/mark-fraud")]
    [AuthorizePermission(Permissions.Conversions.MarkFraud)]
    public async Task<ActionResult<ApiResponse<object?>>> MarkFraudAsync(
        [FromRoute] Guid id,
        [FromBody] MarkFraudConversionRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.MarkFraudAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Danh dau conversion gian lan thanh cong."));
    }

    [HttpPost("{id}/cancel")]
    [AuthorizePermission(Permissions.Conversions.Cancel)]
    public async Task<ActionResult<ApiResponse<object?>>> CancelAsync(
        [FromRoute] Guid id,
        [FromBody] CancelConversionRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.CancelAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Huy conversion thanh cong."));
    }

    [HttpPost("{id}/refund")]
    [AuthorizePermission(Permissions.Conversions.Refund)]
    public async Task<ActionResult<ApiResponse<object?>>> RefundAsync(
        [FromRoute] Guid id,
        [FromBody] RefundConversionRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.RefundAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Hoan tien conversion thanh cong."));
    }

    [HttpPost("{id}/adjust-revenue")]
    [AuthorizePermission(Permissions.Conversions.Adjust)]
    public async Task<ActionResult<ApiResponse<object?>>> AdjustRevenueAsync(
        [FromRoute] Guid id,
        [FromBody] AdjustConversionAmountRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.AdjustRevenueAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Dieu chinh doanh thu hoa hong thanh cong."));
    }

    [HttpPost("{id}/adjust-sale-amount")]
    [AuthorizePermission(Permissions.Conversions.Adjust)]
    public async Task<ActionResult<ApiResponse<object?>>> AdjustSaleAmountAsync(
        [FromRoute] Guid id,
        [FromBody] AdjustConversionAmountRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.AdjustSaleAmountAsync(id, request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Dieu chinh gia tri don hang thanh cong."));
    }

    [HttpPost("bulk-approve")]
    [AuthorizePermission(Permissions.Conversions.Approve)]
    // Gửi batch xuống một luồng nghiệp vụ để kiểm phiên bản và duyệt nhất quán trong giao dịch.
    public async Task<ActionResult<ApiResponse<object?>>> BulkApproveAsync(
        [FromBody] BulkApproveConversionsRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.BulkApproveAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Duyet nhieu conversion thanh cong."));
    }
}
