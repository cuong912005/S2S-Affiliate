using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Exports;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Filtering;

namespace Core.Export.Worker;

public sealed class ReconciliationExportHandler(
    IObjectStorage storage,
    IReconciliationRepository repository,
    IReconciliationItemRepository items,
    IAsyncTaskRepository tasks,
    IOutboxMessageRepository outbox,
    IUnitOfWorkFactory transactions,
    ILogger<ReconciliationExportHandler> logger) : IEventHandler<ReconciliationExportRequestedEvent>
{
    // Chỉ tác vụ đang giữ giai đoạn xuất được công bố tệp kết quả cho phiên đối soát.
    public async Task HandleAsync(ReconciliationExportRequestedEvent message, MessageContext context, CancellationToken cancellationToken = default)
    {
        await using (var acquisition = await transactions.BeginAsync(cancellationToken: cancellationToken))
        {
            if (await repository.AcquireExportAsync(message.ReconciliationId, message.TaskId, acquisition.Transaction, cancellationToken) != 1) return;
            if (await tasks.StartAsync(message.TaskId, acquisition.Transaction, cancellationToken) != 1)
                throw new InvalidOperationException("Reconciliation export task cannot be acquired.");
            await acquisition.CommitAsync(cancellationToken);
        }
        var uploadedKeys = new List<string>();
        var completed = false;
        try
        {
            var entity = await repository.GetByIdAsync(message.ReconciliationId, cancellationToken)
                ?? throw new InvalidOperationException("Reconciliation was not found.");
            // Mỗi tác vụ sở hữu các tệp riêng. Thông điệp cũ không thể ghi đè tệp của lần thử lại.
            var csvKey = $"reconciliations/results/{entity.Id:N}/{message.TaskId:N}/result.csv";
            foreach (var format in new[] { "csv", "xlsx", "pdf" })
            {
                await tasks.HeartbeatAsync(message.TaskId, 85, cancellationToken: cancellationToken);
                await using var file = new FileStream(Path.Combine(Path.GetTempPath(), $"reconciliation-{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                if (format == "csv") await WriteCsvAsync(file, entity.Id, message.TaskId, cancellationToken);
                else await TabularExport.WriteAsync(file, format, "Kết quả đối soát", Metadata(entity), Columns,
                    RowsAsync(entity.Id, message.TaskId, cancellationToken), cancellationToken);
                file.Position = 0;
                var key = Path.ChangeExtension(csvKey, format);
                await storage.UploadAsync(key, file, TabularExport.ContentType(format), cancellationToken);
                uploadedKeys.Add(key);
            }
            var outcomes = await items.GetOutcomeCountsAsync(entity.Id, cancellationToken);
            var total = outcomes.Values.Sum();
            var matched = outcomes.GetValueOrDefault(nameof(ReconciliationOutcome.Matched));
            await using var completion = await transactions.BeginAsync(cancellationToken: cancellationToken);
            if (await repository.CompleteExportAsync(entity.Id, message.TaskId, csvKey,
                entity.SystemSnapshotAt ?? throw new InvalidOperationException("Comparison snapshot is missing."), completion.Transaction, cancellationToken) != 1)
                throw new InvalidOperationException("Reconciliation export lease is no longer active.");
            await tasks.CompleteAsync(message.TaskId, resultUrl: $"/api/v1/reconciliations/{entity.Id}/result/download",
                transaction: completion.Transaction, cancellationToken: cancellationToken);
            await ReconciliationJobEvents.AddOutboxAsync(outbox, KafkaTopics.ReconciliationCompleted, entity.Id,
                new ReconciliationCompletedEvent(entity.Id, message.TaskId, total, matched, total - matched), completion.Transaction, cancellationToken);
            await ReconciliationJobEvents.AddNotificationOutboxAsync(outbox, entity.Id, "reconciliation.completed", "info",
                "reconciliation.completed", entity.AdvertiserId ?? entity.CreatedBy, entity.CampaignId, completion.Transaction, cancellationToken);
            await completion.CommitAsync(cancellationToken);
            completed = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogError(error, "Reconciliation export failed for {ReconciliationId}, task {TaskId}.", message.ReconciliationId, message.TaskId);
            await ReconciliationJobEvents.MarkFailedAsync(repository, tasks, outbox, transactions, message.ReconciliationId,
                message.TaskId, "export_failed", "Khong the xuat ket qua doi soat.", cancellationToken);
        }
        finally
        {
            if (!completed)
                foreach (var key in uploadedKeys)
                    try { await storage.DeleteAsync(key, CancellationToken.None); }
                    catch (Exception error) { logger.LogWarning(error, "Cannot clean incomplete reconciliation export artifact."); }
        }
    }

    // Đọc từng trang kèm heartbeat để xuất nhiều dòng mà vẫn giữ quyền xử lý của task.
    private async IAsyncEnumerable<IReadOnlyList<object?>> RowsAsync(Guid id, Guid taskId, [EnumeratorCancellation] CancellationToken ct)
    {
        for (var page = 1; ; page++)
        {
            var result = await items.GetPagedAsync(id, new QueryFilter { PageIndex = page, PageSize = 200 }, ct);
            if (await tasks.HeartbeatAsync(taskId, 90, cancellationToken: ct) != 1)
                throw new InvalidOperationException("Reconciliation export task is no longer running.");
            foreach (var item in result.Items)
            {
                ct.ThrowIfCancellationRequested();
                yield return new object?[] { item.OrderId, item.Outcome.ToString(), item.Reason ?? item.ReasonCodes,
                    item.SystemStatus, item.UploadedStatus, item.SystemAmount, item.UploadedAmount,
                    item.SystemCurrency, item.UploadedCurrency, item.SystemConvertedAt?.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                    item.UploadedConvertedAt?.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"), item.AmountDifference };
            }
            if (page >= result.TotalPages) break;
        }
    }

    private async Task WriteCsvAsync(Stream stream, Guid id, Guid taskId, CancellationToken ct)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(true), leaveOpen: true);
        await writer.WriteLineAsync("order_id,outcome,reasons,system_status,uploaded_status,system_amount,uploaded_amount,system_currency,uploaded_currency,system_converted_at,uploaded_converted_at,amount_difference".AsMemory(), ct);
        await foreach (var row in RowsAsync(id, taskId, ct))
            await writer.WriteLineAsync(string.Join(',', row.Select(value => Escape(Convert.ToString(value, CultureInfo.InvariantCulture)))).AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private static readonly ExportColumn[] Columns = [new("Mã đơn hàng", 24), new("Kết quả", 22), new("Lý do", 34),
        new("Trạng thái hệ thống", 20), new("Trạng thái đối tác", 20), new("Số tiền hệ thống", 22, true),
        new("Số tiền đối tác", 22, true), new("Tiền tệ hệ thống", 14), new("Tiền tệ đối tác", 14),
        new("Thời gian hệ thống (UTC)", 25), new("Thời gian đối tác (UTC)", 25), new("Chênh lệch", 20, true)];

    private static Dictionary<string, string> Metadata(ReconciliationEntity entity) => new()
    {
        ["Mã phiên"] = entity.Id.ToString(), ["Chiến dịch"] = entity.CampaignId.ToString(),
        ["Kỳ đối soát"] = $"{entity.FromDate:dd/MM/yyyy} - {entity.ToDate:dd/MM/yyyy}",
        ["Mốc dữ liệu (UTC)"] = entity.SystemSnapshotAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
        ["Phạm vi"] = "Toàn bộ kết quả đối soát; số tiền giữ nguyên đơn vị tiền tệ nguồn."
    };
}
