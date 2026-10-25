using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using S2S.Infrastructure.Kafka;

namespace Core.UnitTests;

public sealed class KafkaSecurityConfigTests
{
    [Fact]
    public void SaslSslRequiresCredentials()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Kafka:SecurityProtocol"] = "SaslSsl" }).Build();
        Assert.Throws<InvalidOperationException>(() =>
            KafkaSecurityConfig.Apply(new ProducerConfig(), configuration));
    }

    [Fact]
    public void ConfiguresEveryClientWithScramAndTls()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Kafka:SecurityProtocol"] = "SaslSsl",
                ["Kafka:SaslMechanism"] = "ScramSha512",
                ["Kafka:SaslUsername"] = "test-user",
                ["Kafka:SaslPassword"] = "test-password"
            }).Build();
        var producer = KafkaSecurityConfig.Apply(new ProducerConfig(), configuration);
        var consumer = KafkaSecurityConfig.Apply(new ConsumerConfig(), configuration);
        Assert.Equal(SecurityProtocol.SaslSsl, producer.SecurityProtocol);
        Assert.Equal(SaslMechanism.ScramSha512, consumer.SaslMechanism);
        Assert.Equal("test-user", consumer.SaslUsername);
    }

    [Theory]
    [InlineData("typo")]
    [InlineData("1234")]
    public void InvalidProtocolFailsBeforeClientStartup(string protocol)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Kafka:SecurityProtocol"] = protocol }).Build();
        Assert.Throws<InvalidOperationException>(() =>
            KafkaSecurityConfig.Apply(new ProducerConfig(), configuration));
    }
}
