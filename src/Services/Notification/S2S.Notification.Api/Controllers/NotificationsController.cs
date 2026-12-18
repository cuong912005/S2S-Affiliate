using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using S2S.Contracts.Common;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Hubs;
using S2S.Notification.Api.Persistence;
using S2S.SharedKernel.Exceptions;

namespace S2S.Notification.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/notifications")]
public sealed class NotificationsController(
    NotificationRepository repository,
    IHubContext<NotificationHub> hubContext) : ControllerBase
{
    // Liệt kê thông báo của người dùng hiện tại.
    [HttpGet]
    public async Task<ActionResult<ApiResponse<NotificationPage>>> GetPageAsync(
        [FromQuery] string? cursor,
        [FromQuery] int limit = 20,
        [FromQuery] bool unreadOnly = false,
        [FromQuery] string? category = null,
        [FromQuery] string? severity = null,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100)
        {
            throw new DomainException("invalid_limit", "Limit phải nằm trong khoảng 1-100.");
        }

        if (severity is not null && severity is not ("info" or "warning" or "critical"))
        {
            throw new DomainException("invalid_severity", "Mức độ thông báo không hợp lệ.");
        }

        try
        {
            var page = await repository.GetPageAsync(
                UserId(), limit, cursor, unreadOnly, category, severity, cancellationToken);
            return Ok(ApiResponse<NotificationPage>.Ok(page));
        }
        catch (ArgumentException)
        {
            throw new DomainException("invalid_cursor", "Cursor không hợp lệ.");
        }
    }

    // Đếm thông báo chưa đọc của người dùng hiện tại.
    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<NotificationUnreadCountView>>> GetUnreadCountAsync(CancellationToken cancellationToken)
    {
        var count = await repository.GetUnreadCountAsync(UserId(), cancellationToken);
        return Ok(ApiResponse<NotificationUnreadCountView>.Ok(new NotificationUnreadCountView(count)));
    }

    // Lệnh đọc gắn với user hiện tại rồi đồng bộ số chưa đọc cho các phiên realtime của cùng người.
    [HttpPatch("{id:guid}/read")]
    public async Task<ActionResult<ApiResponse<object?>>> MarkReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = UserId();
        if (!await repository.MarkReadAsync(userId, id, cancellationToken))
        {
            throw DomainException.NotFound("notification_not_found", "Không tìm thấy thông báo.");
        }

        await PushUnreadCountAsync(userId, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Đã đánh dấu thông báo là đã đọc."));
    }

    // Đánh dấu tất cả thông báo của người dùng đã đọc.
    [HttpPost("read-all")]
    public async Task<ActionResult<ApiResponse<object?>>> MarkAllReadAsync(CancellationToken cancellationToken)
    {
        var userId = UserId();
        await repository.MarkAllReadAsync(userId, cancellationToken);
        await PushUnreadCountAsync(userId, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Đã đánh dấu tất cả thông báo là đã đọc."));
    }

    private async Task PushUnreadCountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var count = await repository.GetUnreadCountAsync(userId, cancellationToken);
        await hubContext.Clients.Group(NotificationHub.GroupName(userId))
            .SendAsync("notification.unread-count-changed", count, cancellationToken);
    }

    private Guid UserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new DomainException("unauthorized", "Người dùng chưa đăng nhập.", 401);
    }
}
