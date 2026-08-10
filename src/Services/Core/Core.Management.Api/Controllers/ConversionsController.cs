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

    [HttpPost("bulk-approve")]
    [AuthorizePermission(Permissions.Conversions.Approve)]
    public async Task<ActionResult<ApiResponse<object?>>> BulkApproveAsync(
        [FromBody] BulkApproveConversionsRequest request,
        CancellationToken cancellationToken)
    {
        await conversionBusiness.BulkApproveAsync(request, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Duyet nhieu conversion thanh cong."));
    }
}
