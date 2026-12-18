using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Participation;
using S2S.Core.Business.Participation;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Results;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser), nameof(SystemRole.Publisher))]
public sealed class CampaignParticipationController(CampaignParticipationBusiness business) : ControllerBase
{
    // Xem điều khoản hiện tại và tư cách tham gia chiến dịch.
    [HttpGet("api/v1/campaigns/{id:guid}/participation")]
    public async Task<ActionResult<ApiResponse<CampaignParticipationView>>> Get(Guid id, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.GetAsync(id, ct)));

    // Đọc một phiên bản điều khoản của chiến dịch.
    [HttpGet("api/v1/campaigns/{id:guid}/participation/terms/{version:int}")]
    public async Task<ActionResult<ApiResponse<CampaignTermsView>>> Terms(Guid id, int version, CancellationToken ct) =>
        Ok(ApiResponse<CampaignTermsView>.Ok(await business.GetTermsAsync(id, version, ct)));

    // Truyền cả phiên bản điều khoản và khóa chống lặp để đăng ký không bị tạo lại khi gửi lại request.
    [HttpPost("api/v1/campaigns/{id:guid}/applications")]
    [AuthorizePermission(Permissions.CampaignParticipation.Submit)]
    public async Task<ActionResult<ApiResponse<CampaignParticipationView>>> Submit(Guid id, SubmitCampaignApplicationRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.SubmitAsync(id, request, ct)));

    // Tham gia trực tiếp chiến dịch mở.
    [HttpPost("api/v1/campaigns/{id:guid}/join")]
    [AuthorizePermission(Permissions.CampaignParticipation.ManageOwn)]
    public async Task<ActionResult<ApiResponse<CampaignParticipationView>>> Join(Guid id, JoinCampaignRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.JoinAsync(id, request, ct)));

    // Cập nhật chế độ tham gia và nội dung điều khoản.
    [HttpPut("api/v1/campaigns/{id:guid}/participation")]
    [AuthorizePermission(Permissions.CampaignParticipation.Configure)]
    public async Task<ActionResult<ApiResponse<CampaignParticipationView>>> Configure(Guid id, ConfigureParticipationRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.ConfigureAsync(id, request, ct)));

    // Tìm kiếm các đơn xin tham gia chiến dịch.
    [HttpPost("api/v1/campaign-applications/search")]
    public async Task<ActionResult<ApiResponse<PagedResult<CampaignApplicationView>>>> SearchApplications(ParticipationSearchRequest request, CancellationToken ct) =>
        Ok(ApiResponse<PagedResult<CampaignApplicationView>>.Ok(await business.SearchApplicationsAsync(request, ct)));

    // Tìm kiếm các đối tác đã tham gia chiến dịch.
    [HttpPost("api/v1/campaign-memberships/search")]
    [AuthorizePermission(Permissions.CampaignParticipation.ReadMemberships)]
    public async Task<ActionResult<ApiResponse<PagedResult<CampaignMembershipView>>>> SearchMemberships(ParticipationSearchRequest request, CancellationToken ct) =>
        Ok(ApiResponse<PagedResult<CampaignMembershipView>>.Ok(await business.SearchMembershipsAsync(request, ct)));

    // Duyệt đơn xin tham gia của nhà xuất bản.
    [HttpPost("api/v1/campaign-applications/{id:guid}/approve")]
    [AuthorizePermission(Permissions.CampaignParticipation.Review)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Approve(Guid id, ParticipationCommandRequest request, CancellationToken ct) => ApplicationAction(id, "approve", request, ct);

    // Từ chối đơn xin tham gia và lưu lý do.
    [HttpPost("api/v1/campaign-applications/{id:guid}/reject")]
    [AuthorizePermission(Permissions.CampaignParticipation.Review)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Reject(Guid id, ParticipationCommandRequest request, CancellationToken ct) => ApplicationAction(id, "reject", request, ct);

    // Rút đơn xin tham gia đang chờ xét duyệt.
    [HttpPost("api/v1/campaign-applications/{id:guid}/withdraw")]
    [AuthorizePermission(Permissions.CampaignParticipation.ManageOwn)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Withdraw(Guid id, ParticipationCommandRequest request, CancellationToken ct) => ApplicationAction(id, "withdraw", request, ct);

    // Đình chỉ tư cách tham gia của đối tác.
    [HttpPost("api/v1/campaign-memberships/{id:guid}/suspend")]
    [AuthorizePermission(Permissions.CampaignParticipation.Manage)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Suspend(Guid id, ParticipationCommandRequest request, CancellationToken ct) => MembershipAction(id, "suspend", request, ct);

    // Khôi phục tư cách tham gia của đối tác.
    [HttpPost("api/v1/campaign-memberships/{id:guid}/resume")]
    [AuthorizePermission(Permissions.CampaignParticipation.Manage)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Resume(Guid id, ParticipationCommandRequest request, CancellationToken ct) => MembershipAction(id, "resume", request, ct);

    // Cho nhà xuất bản rời chiến dịch.
    [HttpPost("api/v1/campaign-memberships/{id:guid}/leave")]
    [AuthorizePermission(Permissions.CampaignParticipation.ManageOwn)]
    public Task<ActionResult<ApiResponse<CampaignParticipationView>>> Leave(Guid id, ParticipationCommandRequest request, CancellationToken ct) => MembershipAction(id, "leave", request, ct);

    private async Task<ActionResult<ApiResponse<CampaignParticipationView>>> ApplicationAction(Guid id, string action, ParticipationCommandRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.ApplicationActionAsync(id, action, request, ct)));

    private async Task<ActionResult<ApiResponse<CampaignParticipationView>>> MembershipAction(Guid id, string action, ParticipationCommandRequest request, CancellationToken ct) =>
        Ok(ApiResponse<CampaignParticipationView>.Ok(await business.MembershipActionAsync(id, action, request, ct)));
}
