using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Export.Worker;

public sealed class ReconciliationExportWorker(IServiceProvider services, IConfiguration configuration,
    ILogger<KafkaConsumerWorker<ReconciliationExportRequestedEvent>> logger)
    : KafkaConsumerWorker<ReconciliationExportRequestedEvent>(services, BuildConsumer(configuration), logger)
{
    protected override IReadOnlyCollection<string> Topics => [KafkaTopics.ReconciliationExportRequested];
    protected override bool ReplayFailedRecords => true;

    // Tắt auto commit để xuất tệp xong mới xác nhận sự kiện, tránh mất job khi worker dừng.
    private static IConsumer<string, string> BuildConsumer(IConfiguration configuration) =>
        new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
            GroupId = "s2s-core-reconciliation-export",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            MaxPollIntervalMs = 900000
        }, configuration)).Build();
}
