using System.Data;
using System.Diagnostics;
using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;

namespace Core.Reconciliation.Worker;

public sealed class ReconciliationCompareHandler(
    IReconciliationRepository repository,
    IReconciliationItemRepository itemRepository,
    IAsyncTaskRepository taskRepository,
    IOutboxMessageRepository outbox,
    IUnitOfWorkFactory unitOfWorkFactory,
    ReconciliationMetrics metrics,
    ILogger<ReconciliationCompareHandler> logger) : IEventHandler<ReconciliationCompareRequestedEvent>
{
    // Dựng kết quả và lên lịch xuất cùng giao dịch để không có phiên so sánh xong nhưng mất bước xuất.
    public async Task HandleAsync(ReconciliationCompareRequestedEvent message, MessageContext context, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var comparedItems = 0;
        await using (var acquisition = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken))
        {
            if (await repository.StartPhaseAsync(message.ReconciliationId, message.TaskId, ReconciliationStage.CompareQueued, ReconciliationStage.Comparing, acquisition.Transaction, cancellationToken) != 1) return;
            if (await taskRepository.StartAsync(message.TaskId, acquisition.Transaction, cancellationToken) != 1) throw new InvalidOperationException("Reconciliation compare task cannot be acquired.");
            await acquisition.CommitAsync(cancellationToken);
        }
        try
        {
            var reconciliation = await repository.GetByIdAsync(message.ReconciliationId, cancellationToken) ?? throw new InvalidOperationException("Reconciliation was not found.");
            await repository.UpdateProgressAsync(message.ReconciliationId, ReconciliationStage.Comparing, 10, reconciliation.TotalRows, reconciliation.ValidRows, reconciliation.InvalidRows, cancellationToken: cancellationToken);
            await taskRepository.HeartbeatAsync(message.TaskId, 10, cancellationToken: cancellationToken);
            var snapshotAt = DateTime.UtcNow;
            await using (var comparison = await unitOfWorkFactory.BeginAsync(IsolationLevel.RepeatableRead, cancellationToken))
            {
                await itemRepository.ReplaceComparisonResultsAsync(message.ReconciliationId, comparison.Transaction, cancellationToken);
                await comparison.CommitAsync(cancellationToken);
            }
            await repository.UpdateProgressAsync(message.ReconciliationId, ReconciliationStage.Comparing, 80, reconciliation.TotalRows, reconciliation.ValidRows, reconciliation.InvalidRows, cancellationToken: cancellationToken);
            await taskRepository.HeartbeatAsync(message.TaskId, 80, cancellationToken: cancellationToken);

            var outcomes = await itemRepository.GetOutcomeCountsAsync(message.ReconciliationId, cancellationToken);
            comparedItems = outcomes.Values.Sum();
            await using var completion = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
            if (await repository.QueueExportAsync(message.ReconciliationId, message.TaskId, snapshotAt, completion.Transaction, cancellationToken) != 1)
                throw new InvalidOperationException("Reconciliation compare lease is no longer active.");
            await ReconciliationJobEvents.AddOutboxAsync(outbox, KafkaTopics.ReconciliationExportRequested, message.ReconciliationId,
                new ReconciliationExportRequestedEvent(message.ReconciliationId, message.TaskId), completion.Transaction, cancellationToken);
            await completion.CommitAsync(cancellationToken);
            metrics.RecordCompare(true, comparedItems, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reconciliation compare failed for {ReconciliationId} and task {TaskId}.", message.ReconciliationId, message.TaskId);
            metrics.RecordCompare(false, comparedItems, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await ReconciliationJobEvents.MarkFailedAsync(repository, taskRepository, outbox, unitOfWorkFactory, message.ReconciliationId, message.TaskId, "compare_failed", "Khong the doi soat du lieu.", cancellationToken);
        }
    }
}
