using Microsoft.AspNetCore.Mvc;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Tracking;
using S2S.Infrastructure.Middleware;

namespace S2S.Core.Tracking.Api.Controllers;

[ApiController]
public sealed class ClicksController(ITrackingBusiness trackingBusiness) : ControllerBase
{
    [HttpGet("click/{trackingCode}")]
    // Chỉ redirect sau khi ghi click thành công để mã gửi sang trang đích đã tồn tại trong hệ thống.
    public async Task<IActionResult> TrackAsync(
        [FromRoute] string trackingCode,
        CancellationToken cancellationToken)
    {
        var correlationId = HttpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemName, out var item)
            ? item?.ToString() ?? Guid.NewGuid().ToString("N")
            : Guid.NewGuid().ToString("N");

        var context = new ClickRequestContext(
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            HttpContext.Request.Headers.UserAgent.ToString(),
            HttpContext.Request.Headers.Referer.ToString(),
            correlationId);

        var result = await trackingBusiness.TrackClickAsync(trackingCode, context, cancellationToken);
        Response.Headers["X-Click-Id"] = result.ClickCode;
        return Redirect(result.RedirectUrl);
    }
}
