namespace S2S.Infrastructure.Kafka;

// Khóa message cho phép giữ thứ tự các sự kiện của cùng đối tượng trong một partition.
public interface IEventPublisher
{
    Task PublishAsync<TEvent>(
        string topic,
        TEvent message,
        string? key = null,
        CancellationToken cancellationToken = default);
}
