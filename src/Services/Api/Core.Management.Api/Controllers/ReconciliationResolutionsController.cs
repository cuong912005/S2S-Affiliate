using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Reconciliations;
using S2S.Security.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/reconciliations/{id:guid}/resolutions")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission("reconciliations.read")]
public sealed class ReconciliationResolutionsController(ReconciliationResolutionBusiness business) : ControllerBase
{
    // Quyết định cần quyền riêng vì có thể điều chỉnh số tiền hoặc trạng thái đơn thật.
    [HttpPost]
    [AuthorizePermission("reconciliations.resolve")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ReconciliationResolutionView>>>> Apply(Guid id, ApplyReconciliationResolutionsRequest request, CancellationToken ct)
        => Ok(ApiResponse<IReadOnlyList<ReconciliationResolutionView>>.Ok(await business.ApplyAsync(id, request, ct)));

    // Tìm kiếm lịch sử quyết định xử lý của phiên đối soát.
    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<ReconciliationResolutionView>>>> Search(Guid id, QueryFilter filter, CancellationToken ct)
        => Ok(ApiResponse<PagedResult<ReconciliationResolutionView>>.Ok(await business.SearchAsync(id, filter, ct)));
}
