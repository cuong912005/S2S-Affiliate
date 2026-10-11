using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Npgsql;
using StackExchange.Redis;
using System.Text.Json;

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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Debezium_RoutesInsertedOutboxPayloadToConfiguredTopic()
    {
        var eventId = Guid.NewGuid();
        var messageKey = Guid.NewGuid().ToString();
        var topic = $"integration.outbox.{Guid.NewGuid():N}";
        using (var adminClient = new AdminClientBuilder(new AdminClientConfig
        {
            BootstrapServers = KafkaBootstrapServers
        }).Build())
        {
            await adminClient.CreateTopicsAsync([
                new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }
            ]);
        }
        var occurredAt = DateTime.UtcNow;
        var payload = JsonSerializer.Serialize(new
        {
            eventId,
            eventType = "IntegrationOutboxTestEvent",
            correlationId = Guid.NewGuid().ToString("N"),
            occurredAt,
            changeType = "integration-test"
        });

        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = KafkaBootstrapServers,
            GroupId = $"integration-outbox-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }).Build();
        consumer.Subscribe(topic);

        await using (var connection = new NpgsqlConnection(CoreDatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                """
                insert into outbox_messages(id, topic, message_key, payload_json, occurred_at, created_at)
                values (@id, @topic, @messageKey, @payloadJson, @occurredAt, @createdAt)
                """,
                connection);
            command.Parameters.AddWithValue("id", eventId);
            command.Parameters.AddWithValue("topic", topic);
            command.Parameters.AddWithValue("messageKey", messageKey);
            command.Parameters.AddWithValue("payloadJson", payload);
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            command.Parameters.AddWithValue("createdAt", DateTime.UtcNow);
            await command.ExecuteNonQueryAsync();
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        ConsumeResult<string, string> result;
        try
        {
            result = consumer.Consume(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"Debezium did not publish outbox event {eventId} to {topic} within the timeout.");
            return;
        }

        Assert.Equal(messageKey, result.Message.Key);
        using var document = JsonDocument.Parse(result.Message.Value);
        Assert.Equal(eventId.ToString(), document.RootElement.GetProperty("eventId").GetString());
        Assert.Equal("integration-test", document.RootElement.GetProperty("changeType").GetString());
        Assert.Equal(occurredAt, document.RootElement.GetProperty("occurredAt").GetDateTime());
        Assert.False(document.RootElement.TryGetProperty("before", out _));
        Assert.False(document.RootElement.TryGetProperty("after", out _));
    }
}
