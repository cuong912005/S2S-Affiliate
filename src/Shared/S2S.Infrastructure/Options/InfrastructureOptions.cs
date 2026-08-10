namespace S2S.Infrastructure.Options;

public sealed class InfrastructureOptions
{
    public string? CoreDatabaseConnectionString { get; set; }

    public string? RedisConnectionString { get; set; }

    public string? KafkaBootstrapServers { get; set; }
}
