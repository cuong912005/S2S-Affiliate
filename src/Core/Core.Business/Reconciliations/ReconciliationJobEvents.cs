using System.Data;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Contracts.Notifications;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Events;

namespace S2S.Core.Business.Reconciliations;

public static class ReconciliationJobEvents
{
    // Chỉ đánh dấu lỗi nếu tác vụ còn sở hữu giai đoạn để worker cũ không ghi đè lượt chạy mới.
    public static async Task MarkFailedAsync(IReconciliationRepository repository, IAsyncTaskRepository tasks, IOutboxMessageRepository outbox, IUnitOfWorkFactory factory, Guid reconciliationId, Guid taskId, string code, string message, CancellationToken cancellationToken)
    {
        var reconciliation = await repository.GetByIdAsync(reconciliationId, cancellationToken);
        await using var uow = await factory.BeginAsync(cancellationToken: cancellationToken);
        if (await repository.FailPhaseAsync(reconciliationId, taskId, code, message, uow.Transaction, cancellationToken) != 1) return;
        await tasks.FailAsync(taskId, message, uow.Transaction, cancellationToken);
        await AddOutboxAsync(outbox, KafkaTopics.ReconciliationFailed, reconciliationId, new ReconciliationFailedEvent(reconciliationId, taskId, code, message), uow.Transaction, cancellationToken);
        await AddOutboxAsync(outbox, KafkaTopics.ReconciliationDeadLetter, reconciliationId, new ReconciliationDeadLetterEvent(reconciliationId, taskId, code, message, DateTime.UtcNow), uow.Transaction, cancellationToken);
        if (reconciliation is not null)
        {
            await AddNotificationOutboxAsync(
                outbox,
                reconciliationId,
                "reconciliation.failed",
                "warning",
                "reconciliation.failed",
                reconciliation.AdvertiserId ?? reconciliation.CreatedBy,
                reconciliation.CampaignId,
                uow.Transaction,
                cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
    }

    public static Task AddOutboxAsync(IOutboxMessageRepository outbox, string topic, Guid id, IntegrationEvent message, IDbTransaction transaction, CancellationToken cancellationToken)
        => outbox.AddAsync(new OutboxMessageEntity { Id = Guid.NewGuid(), Topic = topic, MessageKey = id.ToString(), PayloadJson = JsonSerializer.Serialize(message, message.GetType()), OccurredAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow }, transaction, cancellationToken);

    public static Task AddNotificationOutboxAsync(
        IOutboxMessageRepository outbox,
        Guid reconciliationId,
        string eventType,
        string severity,
        string templateCode,
        Guid? recipientId,
        Guid campaignId,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (!recipientId.HasValue || recipientId.Value == Guid.Empty)
        {
            return Task.CompletedTask;
        }

        var now = DateTime.UtcNow;
        var notification = new NotificationRequestedV1(
            Guid.NewGuid(),
            $"reconciliation:{reconciliationId:D}:{eventType}",
            eventType,
            "reconciliation",
            severity,
            [recipientId.Value],
            templateCode,
            new Dictionary<string, string?>
            {
                ["reconciliationId"] = reconciliationId.ToString("D"),
                ["campaignId"] = campaignId.ToString("D")
            },
            "/reconciliations",
            "reconciliation",
            reconciliationId,
            now,
            null);
        return outbox.AddAsync(new OutboxMessageEntity
        {
            Id = notification.EventId,
            Topic = KafkaTopics.NotificationRequested,
            MessageKey = reconciliationId.ToString(),
            PayloadJson = JsonSerializer.Serialize(notification),
            OccurredAt = now,
            CreatedAt = now
        }, transaction, cancellationToken);
    }

}
