namespace S2S.Infrastructure.Kafka;

public interface IEventPublisher
{
    Task PublishAsync<TEvent>(
        string topic,
        TEvent message,
        string? key = null,
        CancellationToken cancellationToken = default);
}
