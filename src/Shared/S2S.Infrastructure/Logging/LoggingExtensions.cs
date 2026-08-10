using Microsoft.Extensions.Logging;
using NLog.Extensions.Logging;

namespace S2S.Infrastructure.Logging;

public static class LoggingExtensions
{
    public static ILoggingBuilder AddS2SNLog(this ILoggingBuilder builder)
    {
        builder.AddNLog();
        return builder;
    }
}
