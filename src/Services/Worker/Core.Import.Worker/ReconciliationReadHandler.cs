using System.Diagnostics;
using System.Text.Json;
using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;

namespace Core.Import.Worker;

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
    // Nhận đúng task trước khi đọc và lưu theo batch để giới hạn bộ nhớ khi nhập tệp lớn.
    public async Task HandleAsync(ReconciliationReadRequestedEvent message, MessageContext context, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var processedRows = 0;
        await using (var acquisition = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken))
        {
            if (await repository.StartPhaseAsync(message.ReconciliationId, message.TaskId, ReconciliationStage.ReadQueued, ReconciliationStage.Reading, acquisition.Transaction, cancellationToken) != 1) return;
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
            await ReconciliationJobEvents.AddOutboxAsync(outbox, KafkaTopics.ReconciliationReadCompleted, message.ReconciliationId,
                new ReconciliationReadCompletedEvent(message.ReconciliationId, message.TaskId, processedRows, valid, invalid), uow.Transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            metrics.RecordRead(true, processedRows, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reconciliation read failed for {ReconciliationId} and task {TaskId}.", message.ReconciliationId, message.TaskId);
            metrics.RecordRead(false, processedRows, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await ReconciliationJobEvents.MarkFailedAsync(repository, taskRepository, outbox, unitOfWorkFactory, message.ReconciliationId, message.TaskId, "read_failed", SafeMessage(ex), cancellationToken);
        }
    }

    // Chỉ công khai lỗi định dạng tệp để lỗi hạ tầng không lộ chi tiết nội bộ cho đối tác.
    private static string SafeMessage(Exception ex) => ex is InvalidDataException ? ex.Message : "Khong the doc va kiem tra file doi soat.";
}

