namespace S2S.Infrastructure.Kafka;

// Truyền cả vị trí message để xử lý và log có thể truy lại chính xác lần giao sự kiện.
public interface IEventHandler<in TEvent>
{
    Task HandleAsync(TEvent message, MessageContext context, CancellationToken cancellationToken = default);
}
