using Microsoft.Extensions.DependencyInjection;

namespace S2S.Infrastructure.Logging;

public static class LoggingServiceCollectionExtensions
{
    public static IServiceCollection AddS2SLogService(this IServiceCollection services)
    {
        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<IQueueLogger, QueueLogger>();
        return services;
    }
}
