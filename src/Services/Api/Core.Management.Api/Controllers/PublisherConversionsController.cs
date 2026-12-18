using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.PublisherConversions;
using S2S.Core.Business.PublisherAudit;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/publisher/conversions")]
[AuthorizeRole(nameof(SystemRole.Publisher))]
[AuthorizePermission(Permissions.PublisherConversions.Read)]
public sealed class PublisherConversionsController(IPublisherConversionBusiness business) : ControllerBase
{
    // Tìm kiếm chuyển đổi của nhà xuất bản hiện tại.
    [HttpPost("search")]
    public async Task<ActionResult<ApiResponse<PagedResult<PublisherConversionView>>>> SearchAsync([FromBody] QueryFilter filter, CancellationToken cancellationToken) =>
        Ok(ApiResponse<PagedResult<PublisherConversionView>>.Ok(await business.SearchAsync(filter, cancellationToken)));

    // Đọc chi tiết chuyển đổi của nhà xuất bản hiện tại.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<PublisherConversionView>>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse<PublisherConversionView>.Ok(await business.GetAsync(id, cancellationToken)));

    // Dùng lịch sử công khai theo quyền Publisher để không lộ payload audit quản trị.
    [HttpGet("{id:guid}/timeline")]
    public async Task<ActionResult<ApiResponse<PublisherConversionTimeline>>> TimelineAsync(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse<PublisherConversionTimeline>.Ok(await business.GetTimelineAsync(id, cancellationToken)));
}
