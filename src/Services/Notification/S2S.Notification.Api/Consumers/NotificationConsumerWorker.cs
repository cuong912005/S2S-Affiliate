using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Services;
using S2S.SharedKernel.Events;

namespace S2S.Notification.Api.Consumers;

public sealed class NotificationConsumerWorker(
    IConsumer<string, string> consumer,
    IProducer<string, string> producer,
    NotificationProcessor processor,
    ILogger<NotificationConsumerWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, int> _attempts = [];

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => ConsumeLoopAsync(stoppingToken), stoppingToken);

    // Giữ message lỗi để retry có giới hạn trước khi đưa sang dead letter và tiến offset.
    private async Task ConsumeLoopAsync(CancellationToken stoppingToken)
    {
        consumer.Subscribe(KafkaTopics.NotificationRequested);
        while (!stoppingToken.IsCancellationRequested)
        {
            ConsumeResult<string, string>? result = null;
            try
            {
                result = consumer.Consume(stoppingToken);
                var message = JsonSerializer.Deserialize<NotificationRequestedV1>(result.Message.Value, JsonOptions)
                    ?? throw new JsonException("Notification payload is empty.");
                await processor.ProcessAsync(
                    message, result.Topic, result.Partition.Value, result.Offset.Value, stoppingToken);
                consumer.Commit(result);
                _attempts.Remove(Position(result));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Cannot process notification message at {Position}.", result is null ? "unknown" : Position(result));
                if (result is not null && IncrementAttempt(result) >= 3)
                {
                    await SendToDeadLetterAsync(result, exception, stoppingToken);
                    consumer.Commit(result);
                    _attempts.Remove(Position(result));
                }
                else
                {
                    if (result is not null)
                    {
                        consumer.Seek(result.TopicPartitionOffset);
                    }
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
            }
        }
    }

    private int IncrementAttempt(ConsumeResult<string, string> result)
    {
        var key = Position(result);
        _attempts[key] = _attempts.GetValueOrDefault(key) + 1;
        return _attempts[key];
    }

    private async Task SendToDeadLetterAsync(ConsumeResult<string, string> result, Exception exception, CancellationToken cancellationToken)
    {
        var headers = new Headers
        {
            { "x-source-topic", Encoding.UTF8.GetBytes(result.Topic) },
            { "x-error-type", Encoding.UTF8.GetBytes(exception.GetType().Name) }
        };
        await producer.ProduceAsync(KafkaTopics.NotificationDeadLetter, new Message<string, string>
        {
            Key = result.Message.Key,
            Value = result.Message.Value,
            Headers = headers
        }, cancellationToken);
    }

    private static string Position(ConsumeResult<string, string> result) =>
        $"{result.Topic}:{result.Partition.Value}:{result.Offset.Value}";

    public override void Dispose()
    {
        consumer.Close();
        consumer.Dispose();
        producer.Dispose();
        base.Dispose();
    }
}
