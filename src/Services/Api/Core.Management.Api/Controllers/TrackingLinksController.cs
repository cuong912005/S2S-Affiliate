using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Tracking;
using S2S.Core.Business.Controllers;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Tracking;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[Route("api/v1/tracking-links")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Publisher))]
[AuthorizePermission(Permissions.TrackingLinks.Read)]
public sealed class TrackingLinksController
    : BaseRestController<TrackingLinkEntity, Guid, CreateTrackingLinkRequest, UpdateTrackingLinkRequest, TrackingLinkView, ITrackingBusiness>
{
    private readonly ITrackingBusiness _trackingBusiness;

    // Xóa mềm liên kết tiếp thị theo phiên bản được gửi.
    [HttpDelete("{id}")]
    [AuthorizePermission(Permissions.TrackingLinks.Delete)]
    public Task<ActionResult<ApiResponse<object?>>> DeleteAsync(Guid id, [FromQuery] string? rowVersion, CancellationToken cancellationToken) =>
        DeleteCoreAsync(id, rowVersion, cancellationToken);

    public TrackingLinksController(ITrackingBusiness trackingBusiness)
        : base(trackingBusiness)
    {
        _trackingBusiness = trackingBusiness;
    }

    // Tạo liên kết tiếp thị cho chiến dịch.
    [HttpPost]
    [AuthorizePermission(Permissions.TrackingLinks.Create)]
    public override Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(
        [FromBody] CreateTrackingLinkRequest dto,
        CancellationToken cancellationToken)
    {
        return base.CreateAsync(dto, cancellationToken);
    }

    // Cập nhật nguồn, mã phụ hoặc trạng thái liên kết.
    [HttpPut("{id}")]
    [AuthorizePermission(Permissions.TrackingLinks.Update)]
    public override Task<ActionResult<ApiResponse<object?>>> UpdateAsync(
        [FromRoute] Guid id,
        [FromBody] UpdateTrackingLinkRequest dto,
        CancellationToken cancellationToken)
    {
        return base.UpdateAsync(id, dto, cancellationToken);
    }

    // Tắt link kèm phiên bản để thao tác từ danh sách cũ không ghi đè trạng thái vừa sửa.
    [HttpPost("{id}/disable")]
    [AuthorizePermission(Permissions.TrackingLinks.Disable)]
    public async Task<ActionResult<ApiResponse<object?>>> DisableAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _trackingBusiness.DisableAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Tat tracking link thanh cong."));
    }
}
