using System.Text.Json;
using Confluent.Kafka;

namespace S2S.Infrastructure.Kafka;

public sealed class KafkaEventPublisher(IProducer<string, string> producer) : IEventPublisher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Giữ khóa caller cấp để các thay đổi cùng đối tượng được định tuyến nhất quán.
    public async Task PublishAsync<TEvent>(
        string topic,
        TEvent message,
        string? key = null,
        CancellationToken cancellationToken = default)
    {
        var kafkaMessage = new Message<string, string>
        {
            Key = key ?? Guid.NewGuid().ToString("N"),
            Value = JsonSerializer.Serialize(message, JsonOptions)
        };

        await producer.ProduceAsync(topic, kafkaMessage, cancellationToken);
    }
}
