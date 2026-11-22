using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Campaigns;
using S2S.Contracts.Common;
using S2S.Core.Business.Controllers;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Campaigns;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[Route("api/v1/campaigns")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
[AuthorizePermission(Permissions.Campaigns.Read)]
public sealed class CampaignsController
    : BaseRestController<CampaignEntity, Guid, CreateCampaignRequest, UpdateCampaignRequest, CampaignView, ICampaignBusiness>
{
    private readonly ICampaignBusiness _campaignBusiness;

    [HttpDelete("{id}")]
    [AuthorizePermission(Permissions.Campaigns.Delete)]
    public Task<ActionResult<ApiResponse<object?>>> DeleteAsync(Guid id, [FromQuery] string? rowVersion, CancellationToken cancellationToken) =>
        DeleteCoreAsync(id, rowVersion, cancellationToken);

    public CampaignsController(ICampaignBusiness campaignBusiness)
        : base(campaignBusiness)
    {
        _campaignBusiness = campaignBusiness;
    }

    [HttpPost]
    [AuthorizePermission(Permissions.Campaigns.Create)]
    public override Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(
        [FromBody] CreateCampaignRequest dto,
        CancellationToken cancellationToken)
    {
        return base.CreateAsync(dto, cancellationToken);
    }

    [HttpPut("{id}")]
    [AuthorizePermission(Permissions.Campaigns.Update)]
    public override Task<ActionResult<ApiResponse<object?>>> UpdateAsync(
        [FromRoute] Guid id,
        [FromBody] UpdateCampaignRequest dto,
        CancellationToken cancellationToken)
    {
        return base.UpdateAsync(id, dto, cancellationToken);
    }

    [HttpPost("{id}/activate")]
    [AuthorizePermission(Permissions.Campaigns.ChangeStatus)]
    public async Task<ActionResult<ApiResponse<object?>>> ActivateAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _campaignBusiness.ActivateAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Kich hoat chien dich thanh cong."));
    }

    [HttpPost("{id}/pause")]
    [AuthorizePermission(Permissions.Campaigns.ChangeStatus)]
    public async Task<ActionResult<ApiResponse<object?>>> PauseAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _campaignBusiness.PauseAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Tam dung chien dich thanh cong."));
    }

    [HttpPost("{id}/end")]
    [AuthorizePermission(Permissions.Campaigns.ChangeStatus)]
    public async Task<ActionResult<ApiResponse<object?>>> EndAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        await _campaignBusiness.EndAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Ket thuc chien dich thanh cong."));
    }

    [HttpPut("{id}/commission")]
    [AuthorizePermission(Permissions.Campaigns.ConfigureCommission)]
    public async Task<ActionResult<ApiResponse<CommissionView>>> UpdateCommissionAsync(
        [FromRoute] Guid id,
        [FromBody] UpdateCommissionRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _campaignBusiness.UpdateCommissionAsync(id, request, cancellationToken);
        return Ok(ApiResponse<CommissionView>.Ok(result, "Cap nhat hoa hong thanh cong."));
    }

    [HttpPost("{id}/postback-credential/rotate")]
    [AuthorizePermission(Permissions.Campaigns.Update)]
    // Đổi khóa tích hợp là thao tác riêng vì ảnh hưởng trực tiếp các postback từ đối tác.
    public async Task<ActionResult<ApiResponse<RotatePostbackCredentialResponse>>> RotatePostbackCredentialAsync(
        [FromRoute] Guid id,
        [FromBody] VersionedRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _campaignBusiness.RotatePostbackCredentialAsync(id, request.RowVersion, cancellationToken);
        return Ok(ApiResponse<RotatePostbackCredentialResponse>.Ok(result, "Tao lai thong tin postback thanh cong."));
    }
}
