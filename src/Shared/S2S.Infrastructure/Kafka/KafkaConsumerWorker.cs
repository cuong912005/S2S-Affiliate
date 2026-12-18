using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace S2S.Infrastructure.Kafka;

public abstract class KafkaConsumerWorker<TEvent>(
    IServiceProvider serviceProvider,
    IConsumer<string, string> consumer,
    ILogger<KafkaConsumerWorker<TEvent>> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected abstract IReadOnlyCollection<string> Topics { get; }
    protected virtual bool ReplayFailedRecords => false;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Task.Run(() => ConsumeLoop(stoppingToken), stoppingToken);
    }

    // Chỉ commit sau handler; lỗi cần phát lại phải giữ offset để không bỏ sót thay đổi nghiệp vụ.
    private async Task ConsumeLoop(CancellationToken stoppingToken)
    {
        consumer.Subscribe(Topics);

        while (!stoppingToken.IsCancellationRequested)
        {
            ConsumeResult<string, string>? result = null;
            try
            {
                result = consumer.Consume(stoppingToken);
                var message = JsonSerializer.Deserialize<TEvent>(result.Message.Value, JsonOptions);

                if (message is null)
                {
                    logger.LogWarning("Kafka message at {Topic}:{Offset} is empty or invalid.", result.Topic, result.Offset.Value);
                    consumer.Commit(result);
                    continue;
                }

                await using var scope = serviceProvider.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<IEventHandler<TEvent>>();
                var context = new MessageContext(
                    result.Topic,
                    result.Message.Key,
                    result.Partition.Value,
                    result.Offset.Value,
                    ReadHeader(result.Message.Headers, "x-correlation-id"));

                await handler.HandleAsync(message, context, stoppingToken);
                consumer.Commit(result);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Cannot process Kafka topics {Topics}.", string.Join(",", Topics));
                if (ReplayFailedRecords && result is not null)
                {
                    // Khi hạ tầng gặp lỗi, giữ lại bản ghi bị lỗi để bản ghi thành công về sau
                    // không thể bỏ qua nó bằng cách commit offset cao hơn trong cùng phân vùng.
                    consumer.Seek(result.TopicPartitionOffset);
                    try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                }
            }
        }
    }

    private static string? ReadHeader(Headers? headers, string key)
    {
        var header = headers?.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        return header is null ? null : System.Text.Encoding.UTF8.GetString(header.GetValueBytes());
    }

    public override void Dispose()
    {
        consumer.Close();
        consumer.Dispose();
        base.Dispose();
    }
}
