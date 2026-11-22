using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using NLog;
using NLog.Extensions.Logging;

namespace S2S.Infrastructure.Logging;

public static class LoggingExtensions
{
    // Thay provider mặc định để một sự kiện không bị ghi lặp qua nhiều pipeline.
    public static ILoggingBuilder AddS2SNLog(this ILoggingBuilder builder, IConfiguration configuration, string environmentName)
    {
        var configPath = StartupExtension.LoadConfig(configuration, environmentName);
        LogManager.Setup().LoadConfigurationFromFile(configPath);
        builder.ClearProviders();
        builder.AddNLog();
        return builder;
    }
}
