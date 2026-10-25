using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Reconciliation.Worker;

public sealed class ReconciliationReadWorker(IServiceProvider services, IConfiguration configuration, ILogger<KafkaConsumerWorker<ReconciliationReadRequestedEvent>> logger)
    : KafkaConsumerWorker<ReconciliationReadRequestedEvent>(services, BuildConsumer(configuration, "s2s-core-reconciliation-read"), logger)
{
    protected override IReadOnlyCollection<string> Topics => [KafkaTopics.ReconciliationReadRequested];
    private static IConsumer<string, string> BuildConsumer(IConfiguration configuration, string groupId) => new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig { BootstrapServers = configuration["Kafka:BootstrapServers"], GroupId = groupId, AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false }, configuration)).Build();
}

public sealed class ReconciliationCompareWorker(IServiceProvider services, IConfiguration configuration, ILogger<KafkaConsumerWorker<ReconciliationCompareRequestedEvent>> logger)
    : KafkaConsumerWorker<ReconciliationCompareRequestedEvent>(services, BuildConsumer(configuration, "s2s-core-reconciliation-compare"), logger)
{
    protected override IReadOnlyCollection<string> Topics => [KafkaTopics.ReconciliationCompareRequested];
    private static IConsumer<string, string> BuildConsumer(IConfiguration configuration, string groupId) => new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig { BootstrapServers = configuration["Kafka:BootstrapServers"], GroupId = groupId, AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false }, configuration)).Build();
}
