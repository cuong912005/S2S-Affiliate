using Confluent.Kafka;
using Npgsql;
using StackExchange.Redis;

namespace Core.IntegrationTests;

public sealed class InfrastructureAvailabilityTests
{
    private static string CoreDatabaseConnectionString => Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
        ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";

    private static string RedisConnectionString => Environment.GetEnvironmentVariable("INTEGRATION_REDIS") ?? "localhost:56379";

    private static string KafkaBootstrapServers => Environment.GetEnvironmentVariable("INTEGRATION_KAFKA") ?? "localhost:29093";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgreSql_ExecutesQueryAgainstIsolatedDatabase()
    {
        await using var connection = new NpgsqlConnection(CoreDatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("select 1", connection);

        var result = await command.ExecuteScalarAsync();

        Assert.Equal(1, result);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Redis_AcceptsIsolatedTestKeys()
    {
        using var multiplexer = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString);
        var database = multiplexer.GetDatabase();
        var key = $"integration:{Guid.NewGuid():N}";

        await database.StringSetAsync(key, "ok", TimeSpan.FromMinutes(1));

        Assert.Equal("ok", await database.StringGetAsync(key));
        await database.KeyDeleteAsync(key);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Kafka_ExposesClusterMetadata()
    {
        using var adminClient = new AdminClientBuilder(new AdminClientConfig
        {
            BootstrapServers = KafkaBootstrapServers
        }).Build();

        var metadata = adminClient.GetMetadata(TimeSpan.FromSeconds(10));

        Assert.DoesNotContain(metadata.Brokers, broker => broker.BrokerId < 0);
        Assert.NotEmpty(metadata.Brokers);
    }
}
