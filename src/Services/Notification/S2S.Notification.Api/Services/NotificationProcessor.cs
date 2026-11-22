using Microsoft.AspNetCore.SignalR;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Hubs;
using S2S.Notification.Api.Persistence;
using S2S.Notification.Api.Rules;

namespace S2S.Notification.Api.Services;

public sealed class NotificationProcessor(
    Npgsql.NpgsqlDataSource dataSource,
    NotificationRepository repository,
    NotificationRuleEvaluator evaluator,
    NotificationTemplateRenderer renderer,
    IHubContext<NotificationHub> hubContext,
    ILogger<NotificationProcessor> logger)
{
    // Lưu thông báo và dấu chống lặp trước khi phát realtime để client chỉ thấy dữ liệu đã commit.
    public async Task ProcessAsync(
        NotificationRequestedV1 request,
        string topic,
        int partition,
        long offset,
        CancellationToken cancellationToken)
    {
        Validate(request);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await repository.TryBeginEventAsync(request.EventId, topic, partition, offset, connection, transaction, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            logger.LogDebug("Skipping duplicate notification event {EventId}.", request.EventId);
            return;
        }

        var deliveries = new List<(Guid UserId, NotificationView View, bool Realtime)>();
        var rendered = renderer.Render(request);
        var actionUrl = NotificationTemplateRenderer.ValidateActionUrl(request.ActionUrl);
        foreach (var userId in request.RecipientUserIds.Where(id => id != Guid.Empty).Distinct())
        {
            var rule = await repository.GetApplicableRuleAsync(
                userId, request.EventType, request.Category, connection, transaction, cancellationToken);
            var decision = evaluator.Evaluate(request, rule);
            if (!decision.Persist)
            {
                logger.LogInformation(
                    "Filtered notification {EventId} for user {UserId}: {Reason}.",
                    request.EventId, userId, decision.FilterReason);
                continue;
            }

            var stored = await repository.InsertNotificationAsync(
                request, userId, rendered, actionUrl, connection, transaction, cancellationToken);
            if (stored is not null)
            {
                deliveries.Add((userId, NotificationRepository.ToView(stored), decision.Realtime));
            }
        }

        await transaction.CommitAsync(cancellationToken);

        foreach (var delivery in deliveries.Where(item => item.Realtime))
        {
            await hubContext.Clients.Group(NotificationHub.GroupName(delivery.UserId))
                .SendAsync("notification.received", delivery.View, cancellationToken);
            var unreadCount = await repository.GetUnreadCountAsync(delivery.UserId, cancellationToken);
            await hubContext.Clients.Group(NotificationHub.GroupName(delivery.UserId))
                .SendAsync("notification.unread-count-changed", unreadCount, cancellationToken);
        }
    }

    private static void Validate(NotificationRequestedV1 request)
    {
        if (request.EventId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.IdempotencyKey)
            || request.IdempotencyKey.Length > 200
            || string.IsNullOrWhiteSpace(request.EventType)
            || string.IsNullOrWhiteSpace(request.Category)
            || request.RecipientUserIds.Count is 0 or > 1000)
        {
            throw new ArgumentException("Notification request is invalid.");
        }

        _ = NotificationRuleEvaluator.SeverityRank(request.Severity);
    }
}
