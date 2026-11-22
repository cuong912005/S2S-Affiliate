namespace S2S.Contracts.Events;

// Event ID chống xử lý trùng, còn correlation ID nối các sự kiện khác nhau trong cùng luồng.
public abstract record IntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
    public string CorrelationId { get; init; } = Guid.NewGuid().ToString("N");
    public string EventType => GetType().Name;
    public int SchemaVersion { get; init; } = 1;
}
