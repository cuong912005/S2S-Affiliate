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

    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationView>>>> SearchAsync(
        [FromBody] QueryFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.GetPagedAsync(filter, cancellationToken);
        return Ok(ApiResponse<PagedResult<ReconciliationView>>.Ok(result));
    }

    [HttpPost]
    [AuthorizePermission(Permissions.Reconciliations.Create)]
    public async Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(
        [FromBody] CreateReconciliationRequest request,
        CancellationToken cancellationToken)
    {
        var id = await reconciliationBusiness.CreateAsync(request, cancellationToken);
        return Ok(ApiResponse<IdResponse<Guid>>.Ok(new IdResponse<Guid>(id), "Tao yeu cau doi soat thanh cong."));
    }

    [HttpGet("{id}/items")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReconciliationItemView>>>> GetItemsAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var result = await reconciliationBusiness.GetItemsAsync(id, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<ReconciliationItemView>>.Ok(result));
    }

    [HttpPost("{id}/apply")]
    [AuthorizePermission(Permissions.Reconciliations.Apply)]
    public async Task<ActionResult<ApiResponse<object?>>> ApplyAsync(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        await reconciliationBusiness.ApplyAsync(id, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Ap dung ket qua doi soat thanh cong."));
    }
}
