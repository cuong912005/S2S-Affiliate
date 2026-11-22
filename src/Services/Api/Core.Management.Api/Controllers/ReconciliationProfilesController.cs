using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Interfaces;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/reconciliation-profiles")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission(Permissions.ReconciliationProfiles.Manage)]
public sealed class ReconciliationProfilesController(IReconciliationProfileBusiness business) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReconciliationProfileView>>>> GetAsync(CancellationToken cancellationToken)
        => Ok(ApiResponse<IReadOnlyList<ReconciliationProfileView>>.Ok(await business.GetAsync(cancellationToken)));

    [HttpPost]
    public async Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync([FromBody] UpsertReconciliationProfileRequest request, CancellationToken cancellationToken)
    { var id = await business.CreateAsync(request, cancellationToken); return StatusCode(StatusCodes.Status201Created, ApiResponse<IdResponse<Guid>>.Ok(new(id))); }

    [HttpPut("{id:guid}")]
    // Giữ kiểm phiên bản ở nghiệp vụ để hai màn hình không ghi đè cấu hình ánh xạ tệp.
    public async Task<ActionResult<ApiResponse<object?>>> UpdateAsync(Guid id, [FromBody] UpsertReconciliationProfileRequest request, CancellationToken cancellationToken)
    { await business.UpdateAsync(id, request, cancellationToken); return Ok(ApiResponse<object?>.Ok(null)); }
}
