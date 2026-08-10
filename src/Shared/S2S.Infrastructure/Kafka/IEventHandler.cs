namespace S2S.Infrastructure.Kafka;

public interface IEventHandler<in TEvent>
{
    Task HandleAsync(TEvent message, MessageContext context, CancellationToken cancellationToken = default);
}
