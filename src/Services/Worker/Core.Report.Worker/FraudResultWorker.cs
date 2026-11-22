using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Report.Worker;

// Tách consumer kết quả Fraud để việc cập nhật rủi ro không dùng nhầm hợp đồng thay đổi đơn.
public sealed class FraudResultConsumer(IConfiguration configuration)
{
    public IConsumer<string, string> Value { get; } =
        new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
            GroupId = "s2s-core-fraud-result-projection",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }, configuration)).Build();

}

public sealed class FraudResultWorker(
    IServiceProvider serviceProvider,
    FraudResultConsumer consumer,
    ILogger<KafkaConsumerWorker<FraudEvaluatedEvent>> logger)
    : KafkaConsumerWorker<FraudEvaluatedEvent>(serviceProvider, consumer.Value, logger)
{
    protected override IReadOnlyCollection<string> Topics => [KafkaTopics.FraudEvaluated];
}
