using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Events;

namespace Core.Report.Worker;

public sealed class ConversionReportWorker(
    IServiceProvider serviceProvider,
    IConsumer<string, string> consumer,
    ILogger<KafkaConsumerWorker<ConversionChangedEvent>> logger)
    : KafkaConsumerWorker<ConversionChangedEvent>(serviceProvider, consumer, logger)
{
    protected override IReadOnlyCollection<string> Topics => KafkaTopics.ConversionChanged;
}
