namespace S2S.Infrastructure.Options;

// Cho phép từng host chỉ cấu hình thành phần hạ tầng mà nó thực sự sử dụng.
public sealed class InfrastructureOptions
{
    public string? CoreDatabaseConnectionString { get; set; }

    public string? RedisConnectionString { get; set; }

    public string? KafkaBootstrapServers { get; set; }
}
