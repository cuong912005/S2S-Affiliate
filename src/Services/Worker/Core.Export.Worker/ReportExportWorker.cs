using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Export.Worker;

// Owns its consumer. Only this loop touches Kafka; database/file work is async.
// At most one unacknowledged record per partition, preventing offset skips.
public sealed class ReportExportWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReportExportWorker> logger) : BackgroundService
{
    private readonly Dictionary<TopicPartition, PendingDelivery> _pending = [];
    private readonly List<PendingDelivery> _retired = [];

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(async () =>
    {
        using var consumer = new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
            GroupId = configuration["Kafka:ReportExportGroupId"] ?? "s2s-core-report-csv-export-v1",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            MaxPollIntervalMs = 900000
        }, configuration))
            .SetPartitionsRevokedHandler((_, partitions) => Revoke(partitions.Select(p => p.TopicPartition)))
            .SetPartitionsLostHandler((_, partitions) => Revoke(partitions.Select(p => p.TopicPartition)))
            .Build();
        consumer.Subscribe(new[] { KafkaTopics.ReportExportRequested, KafkaTopics.ReportExportRetry });
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                foreach (var delivery in _pending.Values.ToArray())
                {
                    if (delivery.DueAt > DateTime.UtcNow) continue;
                    delivery.Work ??= HandleAsync(delivery.Record, delivery.Cancellation.Token);
                    if (!delivery.Work.IsCompleted) continue;
                    try
                    {
                        var retryAt = await delivery.Work;
                        if (retryAt is not null)
                        {
                            // A busy lease or backoff is not an acknowledgement.
                            // Keep polling while this partition waits, then try this record again.
                            delivery.Work = null;
                            delivery.DueAt = retryAt.Value > DateTime.UtcNow ? retryAt.Value : DateTime.UtcNow.AddMilliseconds(100);
                            continue;
                        }
                        consumer.Commit(delivery.Record);
                        if (_pending.TryGetValue(delivery.Record.TopicPartition, out var current) && ReferenceEquals(current, delivery))
                        {
                            if (consumer.Assignment.Contains(delivery.Record.TopicPartition))
                            {
                                if (delivery.BufferedOffset is { } offset)
                                    consumer.Seek(new TopicPartitionOffset(delivery.Record.TopicPartition, new Offset(offset)));
                                consumer.Resume(new[] { delivery.Record.TopicPartition });
                            }
                            _pending.Remove(delivery.Record.TopicPartition);
                            delivery.Cancellation.Dispose();
                        }
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                    catch (Exception error)
                    {
                        logger.LogWarning("Export delivery deferred ({ErrorType}).", error.GetType().Name);
                        // If committing failed, retain the completed result and retry only the
                        // commit. If processing failed, replay this same uncommitted record.
                        if (delivery.Work.IsFaulted || delivery.Work.IsCanceled) delivery.Work = null;
                        delivery.DueAt = DateTime.UtcNow.AddSeconds(2);
                    }
                }
                foreach (var retired in _retired.Where(p => p.Work?.IsCompleted != false).ToArray())
                {
                    if (retired.Work is not null)
                        try { await retired.Work; } catch (Exception error) { logger.LogDebug("Revoked export stopped ({ErrorType}).", error.GetType().Name); }
                    retired.Cancellation.Dispose();
                    _retired.Remove(retired);
                }
                try
                {
                    // Poll even during file writes/backoff, avoiding max.poll.interval
                    // rebalances and allowing unrelated partitions to make progress.
                    var record = consumer.Consume(TimeSpan.FromMilliseconds(100));
                    if (record is null) continue;
                    if (_pending.TryGetValue(record.TopicPartition, out var held))
                    {
                        // Preserve any prefetched record from a paused partition.
                        held.BufferedOffset = Math.Min(held.BufferedOffset ?? record.Offset.Value, record.Offset.Value);
                        consumer.Seek(new TopicPartitionOffset(record.TopicPartition, new Offset(held.BufferedOffset.Value)));
                        consumer.Pause(new[] { record.TopicPartition });
                        continue;
                    }
                    _pending.Add(record.TopicPartition, new(record, CancellationTokenSource.CreateLinkedTokenSource(stoppingToken)));
                    consumer.Pause(new[] { record.TopicPartition });
                }
                catch (ConsumeException error) { logger.LogWarning("Export consume failed ({ErrorType}).", error.Error.Code); }
            }
        }
        finally
        {
            Revoke(_pending.Keys.ToArray());
            var work = _retired.Where(p => p.Work is not null).Select(p => p.Work!).ToArray();
            try { await Task.WhenAll(work).WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (Exception error) { logger.LogDebug("Export shutdown ({ErrorType}).", error.GetType().Name); }
            foreach (var retired in _retired) retired.Cancellation.Dispose();
            consumer.Close();
        }
    }, stoppingToken);

    // Dùng run và sequence của message để phân biệt giao lại với lượt retry mới.
    private async Task<DateTime?> HandleAsync(ConsumeResult<string, string> record, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        ReportExportDeliveryEvent? message;
        try
        {
            message = JsonSerializer.Deserialize<ReportExportDeliveryEvent>(record.Message.Value ?? "", new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (message is null || message.TaskId == Guid.Empty || message.RunId == Guid.Empty || message.Sequence < 0)
                throw new JsonException();
        }
        catch (JsonException)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record.Message.Value ?? ""))).ToLowerInvariant();
            await scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>()
                .DeadLetterInvalidAsync(record.TopicPartitionOffset.ToString(), hash, ct);
            logger.LogWarning("Invalid report export envelope at {Offset}.", record.TopicPartitionOffset);
            return null;
        }
        return await scope.ServiceProvider.GetRequiredService<ReportCsvExportProcessor>().ProcessDeliveryAsync(message, ct);
    }

    // Hủy phần việc của partition đã mất quyền để worker cũ không tiếp tục xác nhận message.
    private void Revoke(IEnumerable<TopicPartition> partitions)
    {
        foreach (var partition in partitions.ToArray())
            if (_pending.Remove(partition, out var delivery))
            {
                delivery.Cancellation.Cancel();
                _retired.Add(delivery);
            }
    }

    private sealed class PendingDelivery(ConsumeResult<string, string> record, CancellationTokenSource cancellation)
    {
        public ConsumeResult<string, string> Record { get; } = record;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public DateTime DueAt { get; set; } = DateTime.MinValue;
        public long? BufferedOffset { get; set; }
        public Task<DateTime?>? Work { get; set; }
    }
}
