using System.Text.Json;
using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Report.Worker;

// Owns its consumer; projection and export must never share an IConsumer instance.
public sealed class ReportExportWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReportExportWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(async () =>
    {
        using var consumer = new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"], GroupId = "s2s-core-report-csv-export-v1",
            AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false, MaxPollIntervalMs = 900000
        }, configuration)).Build();
        consumer.Subscribe(KafkaTopics.ReportExportRequested);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var result = consumer.Consume(TimeSpan.FromSeconds(1));
                    if (result is null) continue;
                    ReportExportRequestedEvent? message;
                    try { message = JsonSerializer.Deserialize<ReportExportRequestedEvent>(result.Message.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
                    catch (JsonException) { logger.LogWarning("Invalid report export envelope at offset {Offset}.", result.Offset.Value); consumer.Commit(result); continue; }
                    if (message is not null)
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        // The event is a wake-up signal. Payload/scope are always loaded by task ID.
                        await scope.ServiceProvider.GetRequiredService<ReportCsvExportProcessor>().ProcessAsync(message.TaskId, stoppingToken);
                    }
                    consumer.Commit(result);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    logger.LogWarning("Report export consumer failed ({ErrorType}); durable tasks remain recoverable.", error.GetType().Name);
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
        }
        finally { consumer.Close(); }
    }, stoppingToken);
}

// Recovers persisted tasks after a missed notification, broker outage or process crash.
// This scans task state, never the Core outbox (Debezium remains its only publisher).
public sealed class ReportExportRecoveryWorker(IServiceScopeFactory scopes, ILogger<ReportExportRecoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
                foreach (var id in await repository.RecoverableAsync(stoppingToken))
                    await scope.ServiceProvider.GetRequiredService<ReportCsvExportProcessor>().ProcessAsync(id, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("Export recovery failed ({ErrorType}).", error.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
