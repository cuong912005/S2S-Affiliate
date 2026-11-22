using Confluent.Kafka;
using Microsoft.Extensions.Configuration;

namespace S2S.Infrastructure.Kafka;

public static class KafkaSecurityConfig
{
    // Báo lỗi ngay khi cấu hình giao thức sai để không âm thầm dùng kết nối khác dự kiến.
    public static T Apply<T>(T config, IConfiguration configuration) where T : ClientConfig
    {
        var protocol = configuration["Kafka:SecurityProtocol"] ?? "Plaintext";
        if (!Enum.TryParse<SecurityProtocol>(protocol, true, out var parsed)
            || !Enum.IsDefined(parsed))
            throw new InvalidOperationException("Invalid Kafka:SecurityProtocol.");
        config.SecurityProtocol = parsed;
        if (parsed is SecurityProtocol.SaslSsl or SecurityProtocol.SaslPlaintext)
        {
            var mechanism = configuration["Kafka:SaslMechanism"] ?? "ScramSha512";
            if (!Enum.TryParse<SaslMechanism>(mechanism, true, out var parsedMechanism)
                || !Enum.IsDefined(parsedMechanism))
                throw new InvalidOperationException("Invalid Kafka:SaslMechanism.");
            config.SaslMechanism = parsedMechanism;
            config.SaslUsername = Required(configuration, "Kafka:SaslUsername");
            config.SaslPassword = Required(configuration, "Kafka:SaslPassword");
        }
        if (!string.IsNullOrWhiteSpace(configuration["Kafka:SslCaLocation"]))
            config.SslCaLocation = configuration["Kafka:SslCaLocation"];
        return config;
    }

    private static string Required(IConfiguration configuration, string key) =>
        !string.IsNullOrWhiteSpace(configuration[key]) ? configuration[key]!
            : throw new InvalidOperationException($"Missing {key}.");
}
