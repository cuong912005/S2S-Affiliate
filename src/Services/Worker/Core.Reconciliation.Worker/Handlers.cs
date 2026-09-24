using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Contracts.Notifications;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Messaging;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Filtering;

namespace Core.Reconciliation.Worker;

public sealed class ReconciliationReadHandler(
    IObjectStorage storage,
    IReconciliationImportService importer,
    IReconciliationRepository repository,
    IReconciliationImportRowRepository rowRepository,
    IAsyncTaskRepository taskRepository,
    IOutboxMessageRepository outbox,
    IUnitOfWorkFactory unitOfWorkFactory,
    ReconciliationMetrics metrics,
    ILogger<ReconciliationReadHandler> logger) : IEventHandler<ReconciliationReadRequestedEvent>
{
    public async Task HandleAsync(ReconciliationReadRequestedEvent message, MessageContext context, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var processedRows = 0;
        await using (var acquisition = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken))
        {
            if (await repository.ChangeStageAsync(message.ReconciliationId, ReconciliationStage.ReadQueued, ReconciliationStage.Reading, AsyncTaskStatus.Running, message.TaskId, acquisition.Transaction, cancellationToken) != 1) return;
            if (await taskRepository.StartAsync(message.TaskId, acquisition.Transaction, cancellationToken) != 1) throw new InvalidOperationException("Reconciliation read task cannot be acquired.");
            await acquisition.CommitAsync(cancellationToken);
        }
        await repository.UpdateProgressAsync(message.ReconciliationId, ReconciliationStage.Reading, 5, 0, 0, 0, cancellationToken: cancellationToken);
        try
        {
            var reconciliation = await repository.GetByIdAsync(message.ReconciliationId, cancellationToken) ?? throw new InvalidOperationException("Reconciliation was not found.");
            var profile = string.IsNullOrWhiteSpace(reconciliation.ProfileSnapshotJson)
                ? new ReconciliationImportProfile()
                : JsonSerializer.Deserialize<ReconciliationImportProfile>(reconciliation.ProfileSnapshotJson) ?? new ReconciliationImportProfile();
            await using var stream = await storage.OpenReadAsync(message.ObjectStorageKey, cancellationToken);
            await rowRepository.DeleteByReconciliationIdAsync(message.ReconciliationId, cancellationToken: cancellationToken);
            var batch = new List<ReconciliationImportRowEntity>(2_000);
            var valid = 0;
            var invalid = 0;
            await foreach (var row in importer.ReadAsync(stream, profile, cancellationToken))
            {
                processedRows++;
                if (row.IsValid) valid++; else invalid++;
                batch.Add(new ReconciliationImportRowEntity
                {
                    Id = Guid.NewGuid(), RowNumber = row.RowNumber, NormalizedOrderId = row.OrderId,
                    NormalizedStatus = row.Status, NormalizedAmount = row.OrderAmount, NormalizedCurrency = row.Currency,
                    NormalizedConvertedAt = row.ConvertedAt, ValidationStatus = row.IsValid ? "Valid" : "Invalid",
                    ErrorCodes = JsonSerializer.Serialize(row.Errors),
                    RawJson = JsonSerializer.Serialize(new { row.OrderId, row.Status, row.OrderAmount, row.Currency, row.ConvertedAt }),
                    CreatedAt = DateTime.UtcNow
                });
                if (batch.Count < 2_000) continue;
                await rowRepository.InsertBatchAsync(message.ReconciliationId, batch, cancellationToken: cancellationToken);
                batch.Clear();
                var progress = Math.Min(65, 5 + (processedRows * 60 / Math.Max(1, profile.MaxRows)));
                await repository.UpdateProgressAsync(message.ReconciliationId, ReconciliationStage.Reading, progress, processedRows, valid, invalid, cancellationToken: cancellationToken);
                await taskRepository.HeartbeatAsync(message.TaskId, progress, cancellationToken: cancellationToken);
            }
            if (batch.Count > 0) await rowRepository.InsertBatchAsync(message.ReconciliationId, batch, cancellationToken: cancellationToken);
            await repository.UpdateProgressAsync(message.ReconciliationId, ReconciliationStage.Validating, 70, processedRows, valid, invalid, cancellationToken: cancellationToken);
            await taskRepository.HeartbeatAsync(message.TaskId, 70, cancellationToken: cancellationToken);

            await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
            if (await repository.CompleteReadAsync(message.ReconciliationId, message.TaskId, processedRows, valid, invalid, uow.Transaction, cancellationToken) != 1)
                throw new InvalidOperationException("Reconciliation read lease is no longer active.");
            await taskRepository.CompleteAsync(message.TaskId, transaction: uow.Transaction, cancellationToken: cancellationToken);
            await AddOutboxAsync(outbox, KafkaTopics.ReconciliationReadCompleted, message.ReconciliationId,
                new ReconciliationReadCompletedEvent(message.ReconciliationId, message.TaskId, processedRows, valid, invalid), uow.Transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            metrics.RecordRead(true, processedRows, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reconciliation read failed for {ReconciliationId} and task {TaskId}.", message.ReconciliationId, message.TaskId);
            metrics.RecordRead(false, processedRows, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await MarkFailedAsync(repository, taskRepository, outbox, unitOfWorkFactory, message.ReconciliationId, message.TaskId, "read_failed", SafeMessage(ex), cancellationToken);
        }
    }

    internal static async Task MarkFailedAsync(IReconciliationRepository repository, IAsyncTaskRepository tasks, IOutboxMessageRepository outbox, IUnitOfWorkFactory factory, Guid reconciliationId, Guid taskId, string code, string message, CancellationToken cancellationToken)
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

    internal static Task AddOutboxAsync(IOutboxMessageRepository outbox, string topic, Guid id, IntegrationEvent message, IDbTransaction transaction, CancellationToken cancellationToken)
        => outbox.AddAsync(new OutboxMessageEntity { Id = Guid.NewGuid(), Topic = topic, MessageKey = id.ToString(), PayloadJson = JsonSerializer.Serialize(message, message.GetType()), OccurredAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow }, transaction, cancellationToken);

    internal static Task AddNotificationOutboxAsync(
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

    private static string SafeMessage(Exception ex) => ex is InvalidDataException ? ex.Message : "Khong the doc va kiem tra file doi soat.";
}

public sealed class ReconciliationCompareHandler(
    IObjectStorage storage,
    IReconciliationRepository repository,
    IReconciliationItemRepository itemRepository,
    IAsyncTaskRepository taskRepository,
    IOutboxMessageRepository outbox,
    IUnitOfWorkFactory unitOfWorkFactory,
    ReconciliationMetrics metrics,
    ILogger<ReconciliationCompareHandler> logger) : IEventHandler<ReconciliationCompareRequestedEvent>
{
    public async Task HandleAsync(ReconciliationCompareRequestedEvent message, MessageContext context, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var comparedItems = 0;
        await using (var acquisition = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken))
        {
            if (await repository.ChangeStageAsync(message.ReconciliationId, ReconciliationStage.CompareQueued, ReconciliationStage.Comparing, AsyncTaskStatus.Running, message.TaskId, acquisition.Transaction, cancellationToken) != 1) return;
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

            var resultKey = $"reconciliations/results/{message.ReconciliationId:N}/result.csv";
            await ExportCsvAsync(message.ReconciliationId, resultKey, cancellationToken);
            var outcomes = await itemRepository.GetOutcomeCountsAsync(message.ReconciliationId, cancellationToken);
            var total = outcomes.Values.Sum();
            comparedItems = total;
            var matched = outcomes.GetValueOrDefault(nameof(ReconciliationOutcome.Matched));
            await using var completion = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
            if (await repository.CompleteCompareAsync(message.ReconciliationId, message.TaskId, resultKey, snapshotAt, completion.Transaction, cancellationToken) != 1)
                throw new InvalidOperationException("Reconciliation compare lease is no longer active.");
            await taskRepository.CompleteAsync(message.TaskId, resultUrl: $"/api/v1/reconciliations/{message.ReconciliationId}/result/download", transaction: completion.Transaction, cancellationToken: cancellationToken);
            await ReconciliationReadHandler.AddOutboxAsync(outbox, KafkaTopics.ReconciliationCompleted, message.ReconciliationId,
                new ReconciliationCompletedEvent(message.ReconciliationId, message.TaskId, total, matched, total - matched), completion.Transaction, cancellationToken);
            await ReconciliationReadHandler.AddNotificationOutboxAsync(
                outbox,
                message.ReconciliationId,
                "reconciliation.completed",
                "info",
                "reconciliation.completed",
                reconciliation.AdvertiserId ?? reconciliation.CreatedBy,
                reconciliation.CampaignId,
                completion.Transaction,
                cancellationToken);
            await completion.CommitAsync(cancellationToken);
            metrics.RecordCompare(true, comparedItems, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reconciliation compare failed for {ReconciliationId} and task {TaskId}.", message.ReconciliationId, message.TaskId);
            metrics.RecordCompare(false, comparedItems, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await ReconciliationReadHandler.MarkFailedAsync(repository, taskRepository, outbox, unitOfWorkFactory, message.ReconciliationId, message.TaskId, "compare_failed", "Khong the doi soat du lieu.", cancellationToken);
        }
    }

    private async Task ExportCsvAsync(Guid reconciliationId, string resultKey, CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"reconciliation-{Guid.NewGuid():N}.csv");
        try
        {
            await using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            {
                await writer.WriteLineAsync("order_id,outcome,reasons,system_status,uploaded_status,system_amount,uploaded_amount,system_currency,uploaded_currency,system_converted_at,uploaded_converted_at,amount_difference");
                var page = 1;
                while (true)
                {
                    var result = await itemRepository.GetPagedAsync(reconciliationId, new QueryFilter { PageIndex = page, PageSize = 200 }, cancellationToken);
                    foreach (var item in result.Items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var values = new[] { item.OrderId, item.Outcome.ToString(), item.Reason, item.SystemStatus, item.UploadedStatus,
                            Format(item.SystemAmount), Format(item.UploadedAmount), item.SystemCurrency, item.UploadedCurrency,
                            Format(item.SystemConvertedAt), Format(item.UploadedConvertedAt), Format(item.AmountDifference) };
                        await writer.WriteLineAsync(string.Join(',', values.Select(Escape)));
                    }
                    if (page >= result.TotalPages) break;
                    page++;
                }
            }
            await using var input = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await storage.UploadAsync(resultKey, input, "text/csv", cancellationToken);
        }
        finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
    }

    private static string? Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? Format(DateTime? value) => value?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static string Escape(string? value) { var text = value ?? string.Empty; return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text; }
}
