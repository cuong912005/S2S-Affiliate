using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;

namespace S2S.Core.Management.Api.Workers;

// Tắt auto commit để quyết định Fraud chỉ được xác nhận sau khi handler Core xử lý xong.
public sealed class FraudReviewCommandConsumer(IConfiguration configuration)
{
    public IConsumer<string,string> Value {get;}=new ConsumerBuilder<string,string>(KafkaSecurityConfig.Apply(new ConsumerConfig {
        BootstrapServers=configuration["Kafka:BootstrapServers"],GroupId="s2s-core-fraud-review-commands",AutoOffsetReset=AutoOffsetReset.Earliest,EnableAutoCommit=false
    },configuration)).Build();
}
public sealed class FraudReviewCommandWorker(IServiceProvider services,FraudReviewCommandConsumer consumer,ILogger<KafkaConsumerWorker<FraudReviewResolvedV1>> logger)
    : KafkaConsumerWorker<FraudReviewResolvedV1>(services,consumer.Value,logger)
{
    protected override IReadOnlyCollection<string> Topics => ["fraud.review.resolved.v1"];
}
