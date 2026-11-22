using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace S2S.Notification.Api.Hubs;

[Authorize]
public sealed class NotificationHub : Hub
{
    // Gắn kết nối vào nhóm theo claim để client không tự đăng ký nhận thông báo của người khác.
    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(userId));
        }

        await base.OnConnectedAsync();
    }

    public static string GroupName(Guid userId) => $"user:{userId:D}";
    private static string GroupName(string userId) => $"user:{userId.ToLowerInvariant()}";
}
