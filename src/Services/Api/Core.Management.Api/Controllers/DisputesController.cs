using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Disputes;
using S2S.Core.Business.Disputes;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[ApiController]
[Route("api/v1/disputes")]
[AuthorizeRole(nameof(SystemRole.Admin),nameof(SystemRole.Publisher),nameof(SystemRole.Advertiser))]
public sealed class DisputesController(DisputeBusiness business) : ControllerBase
{
    [HttpPost]
    [AuthorizePermission(Permissions.Disputes.Create)]
    public async Task<IActionResult> Create(CreateDisputeRequest request,CancellationToken ct) => Ok(ApiResponse<DisputeView>.Ok(await business.CreateAsync(request,ct)));
    [HttpPost("search")]
    [AuthorizePermission(Permissions.Disputes.ReadOwn)]
    public async Task<IActionResult> Search(DisputeSearchRequest request,CancellationToken ct) => Ok(ApiResponse<IReadOnlyList<DisputeView>>.Ok(await business.SearchAsync(request,ct)));
    [HttpGet("{id:guid}")]
    [AuthorizePermission(Permissions.Disputes.ReadOwn)]
    // Không cache chi tiết khiếu nại vì quyền xem và bằng chứng có thể thay đổi giữa các lần đọc.
    public async Task<IActionResult> Get(Guid id,CancellationToken ct) { Response.Headers.CacheControl="no-store"; return Ok(ApiResponse<DisputeDetail>.Ok(await business.GetAsync(id,ct))); }
    [HttpPost("{id:guid}/messages")]
    [AuthorizePermission(Permissions.Disputes.Respond)]
    public async Task<IActionResult> Message(Guid id,DisputeMessageRequest request,CancellationToken ct) => Ok(ApiResponse<DisputeView>.Ok(await business.AddMessageAsync(id,request,ct)));
    [HttpPost("{id:guid}/assign")]
    [AuthorizePermission(Permissions.Disputes.Assign)]
    public Task<IActionResult> Assign(Guid id,DisputeActionRequest request,CancellationToken ct) => Act(id,"assign",request,ct);
    [HttpPost("{id:guid}/resolve")]
    [AuthorizePermission(Permissions.Disputes.Resolve)]
    public Task<IActionResult> Resolve(Guid id,DisputeActionRequest request,CancellationToken ct) => Act(id,"resolve",request,ct);
    [HttpPost("{id:guid}/withdraw")]
    [AuthorizePermission(Permissions.Disputes.Respond)]
    public Task<IActionResult> Withdraw(Guid id,DisputeActionRequest request,CancellationToken ct) => Act(id,"withdraw",request,ct);
    [HttpPost("{id:guid}/escalate")]
    [AuthorizePermission(Permissions.Disputes.Respond)]
    public Task<IActionResult> Escalate(Guid id,DisputeActionRequest request,CancellationToken ct) => Act(id,"escalate",request,ct);
    private async Task<IActionResult> Act(Guid id,string action,DisputeActionRequest request,CancellationToken ct) => Ok(ApiResponse<DisputeView>.Ok(await business.ActAsync(id,action,request,ct)));
    [HttpPost("{id:guid}/attachments")]
    [AuthorizePermission(Permissions.Disputes.Respond)]
    [RequestSizeLimit(5500000)]
    // Bằng chứng đi qua kiểm tra quyền và nội dung của nghiệp vụ trước khi được lưu.
    public async Task<IActionResult> Upload(Guid id,[FromForm] IFormFile file,[FromForm] string rowVersion,[FromForm] string visibility,CancellationToken ct)
    { await using var content=file.OpenReadStream(); return Ok(ApiResponse<DisputeAttachmentView>.Ok(await business.UploadAsync(id,rowVersion,visibility,file.FileName,file.ContentType,content,ct))); }
    [HttpGet("{id:guid}/attachments/{attachmentId:guid}/download")]
    [AuthorizePermission(Permissions.Disputes.ReadOwn)]
    public async Task<IActionResult> Download(Guid id,Guid attachmentId,CancellationToken ct)
    { Response.Headers.CacheControl="no-store"; Response.Headers["X-Content-Type-Options"]="nosniff"; var result=await business.DownloadAsync(id,attachmentId,ct); return File(result.Content,result.ContentType,result.Name); }
}
