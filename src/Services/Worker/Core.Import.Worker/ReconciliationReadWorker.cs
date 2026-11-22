using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Import.Worker;

public sealed class ReconciliationReadWorker(IServiceProvider services, IConfiguration configuration, ILogger<KafkaConsumerWorker<ReconciliationReadRequestedEvent>> logger)
    : KafkaConsumerWorker<ReconciliationReadRequestedEvent>(services, BuildConsumer(configuration, "s2s-core-reconciliation-read"), logger)
{
    protected override IReadOnlyCollection<string> Topics => [KafkaTopics.ReconciliationReadRequested];
    protected override bool ReplayFailedRecords => true;
    // Cho phép lượt đọc dài hơn giữa các lần poll để tệp lớn không gây rebalance sớm.
    private static IConsumer<string, string> BuildConsumer(IConfiguration configuration, string groupId) => new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig { BootstrapServers = configuration["Kafka:BootstrapServers"], GroupId = groupId, AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false, MaxPollIntervalMs = 900000 }, configuration)).Build();
}

