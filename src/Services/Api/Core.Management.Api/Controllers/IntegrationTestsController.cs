using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Integrations;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.Integrations;
using S2S.Infrastructure.Middleware;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
public sealed class IntegrationTestsController(IIntegrationSandboxBusiness business) : ControllerBase
{
    // Tạo phiên sandbox tích hợp cho chiến dịch.
    [HttpPost("campaigns/{campaignId:guid}/integration-tests")]
    [AuthorizePermission(Permissions.Integrations.Run)]
    public async Task<ActionResult<ApiResponse<IntegrationSessionCreated>>> CreateSession(Guid campaignId, CreateIntegrationSessionRequest request, CancellationToken ct)
    {
        NoStore();
        return Ok(ApiResponse<IntegrationSessionCreated>.Ok(await business.CreateSessionAsync(campaignId, request, ct)));
    }

    // Liệt kê các phiên sandbox của chiến dịch.
    [HttpGet("campaigns/{campaignId:guid}/integration-tests")]
    [AuthorizePermission(Permissions.Integrations.Run)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<IntegrationSessionView>>>> Sessions(Guid campaignId, CancellationToken ct)
    {
        NoStore();
        return Ok(ApiResponse<IReadOnlyList<IntegrationSessionView>>.Ok(await business.ListSessionsAsync(campaignId, ct)));
    }

    // Thu hồi phiên sandbox đang được dùng.
    [HttpPost("integration-tests/{id:guid}/revoke")]
    [AuthorizePermission(Permissions.Integrations.Run)]
    public async Task<ActionResult<ApiResponse<object?>>> Revoke(Guid id, CancellationToken ct)
    {
        NoStore(); await business.RevokeSessionAsync(id, ct);
        return Ok(ApiResponse<object?>.Ok(null));
    }

    // Tạo lượt nhấp trong phiên sandbox.
    [HttpPost("integration-tests/{id:guid}/clicks")]
    [AuthorizePermission(Permissions.Integrations.Run)]
    public async Task<ActionResult<ApiResponse<SandboxClickView>>> Click(Guid id, CreateSandboxClickRequest request, CancellationToken ct)
    {
        NoStore();
        return Ok(ApiResponse<SandboxClickView>.Ok(await business.CreateClickAsync(id, request, ct)));
    }

    // Nhận và kiểm tra postback trong sandbox.
    [HttpPost("integration-tests/{id:guid}/postbacks")]
    [AuthorizePermission(Permissions.Integrations.Run)]
    public async Task<ActionResult<ApiResponse<SandboxPostbackResult>>> Postback(Guid id, PostbackConversionRequest request,
        [FromHeader(Name = "X-Sandbox-Api-Key")] string? apiKey, CancellationToken ct)
    {
        NoStore();
        var correlation = HttpContext.Items[CorrelationIdMiddleware.ItemName]?.ToString() ?? Guid.NewGuid().ToString("N");
        return Ok(ApiResponse<SandboxPostbackResult>.Ok(await business.PostbackAsync(id, apiKey ?? "", request, correlation, ct)));
    }

    // Tìm lịch sử kiểm tra postback của chiến dịch.
    [HttpPost("campaigns/{campaignId:guid}/postback-attempts/search")]
    [AuthorizePermission(Permissions.Integrations.ReadLogs)]
    public async Task<ActionResult<ApiResponse<IntegrationPage<PostbackAttemptView>>>> Attempts(Guid campaignId, PostbackAttemptSearch request, CancellationToken ct)
    {
        NoStore();
        return Ok(ApiResponse<IntegrationPage<PostbackAttemptView>>.Ok(await business.SearchAttemptsAsync(campaignId, request, ct)));
    }

    // Ngăn cache phản hồi sandbox vì chúng có thể chứa khóa thử chỉ được trả lúc tạo phiên.
    private void NoStore() => Response.Headers.CacheControl = "no-store";
}
