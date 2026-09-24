namespace S2S.Contracts.Events;

public abstract record IntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
    public string CorrelationId { get; init; } = Guid.NewGuid().ToString("N");
    public string EventType => GetType().Name;
    public int SchemaVersion { get; init; } = 1;
}
