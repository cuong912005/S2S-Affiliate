namespace S2S.Infrastructure.Kafka;

public sealed record MessageContext(
    string Topic,
    string? Key,
    int Partition,
    long Offset,
    string? CorrelationId);
