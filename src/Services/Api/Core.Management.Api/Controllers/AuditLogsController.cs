using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Audit;
using AuditLogView = S2S.Contracts.Audit.AuditLogView;
using S2S.Contracts.Common;
using S2S.Core.Business.PublisherAudit;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/audit-logs")]
[AuthorizeRole(nameof(SystemRole.Admin))]
[AuthorizePermission(Permissions.AuditLogs.Read)]
public sealed class AuditLogsController(IAuditSearchBusiness business) : ControllerBase
{
    // Tìm kiếm và phân trang nhật ký kiểm toán.
    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<AuditLogView>>>> SearchAsync([FromBody] QueryFilter filter, CancellationToken cancellationToken) =>
        Ok(ApiResponse<PagedResult<AuditLogView>>.Ok(await business.SearchAsync(filter, cancellationToken)));

    // Chi tiết audit đi qua lớp lọc payload để dữ liệu nội bộ không được công khai nguyên dạng.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<AuditLogDetailView>>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse<AuditLogDetailView>.Ok(await business.GetAsync(id, cancellationToken)));
}
