namespace S2S.Infrastructure.Kafka;

// Giữ topic, partition và offset để phân biệt các lần giao lại của cùng sự kiện.
public sealed record MessageContext(
    string Topic,
    string? Key,
    int Partition,
    long Offset,
    string? CorrelationId);
