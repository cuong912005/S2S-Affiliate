using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.Interfaces;
using S2S.Infrastructure.Middleware;

namespace S2S.Core.Postback.Api.Controllers;

[ApiController]
[Route("api/v1/postbacks")]
public sealed class PostbacksController(IPostbackBusiness postbackBusiness) : ControllerBase
{
    [HttpPost("{campaignCode}")]
    // Dùng khóa và chữ ký chiến dịch cho giao tiếp đối tác thay vì phụ thuộc phiên trình duyệt.
    public async Task<ActionResult<ApiResponse<PostbackConversionResponse>>> ReceiveConversionAsync(
        [FromRoute] string campaignCode,
        [FromHeader(Name = "X-Api-Key")] string? apiKey,
        [FromBody] PostbackConversionRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Unauthorized(ApiResponse<PostbackConversionResponse>.Fail("missing_api_key", "Thieu header X-Api-Key."));
        }

        var correlationId = HttpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemName, out var item)
            ? item?.ToString() ?? Guid.NewGuid().ToString("N")
            : Guid.NewGuid().ToString("N");

        var result = await postbackBusiness.ReceiveConversionAsync(campaignCode, apiKey, request, correlationId, cancellationToken);
        return Ok(ApiResponse<PostbackConversionResponse>.Ok(result));
    }
}
