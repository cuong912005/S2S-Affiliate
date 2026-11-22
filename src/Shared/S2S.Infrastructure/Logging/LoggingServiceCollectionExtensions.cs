using Microsoft.Extensions.DependencyInjection;

namespace S2S.Infrastructure.Logging;

public static class LoggingServiceCollectionExtensions
{
    // Logger không giữ dữ liệu request nên có thể dùng chung để giảm khởi tạo giữa các job.
    public static IServiceCollection AddS2SLogService(this IServiceCollection services)
    {
        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<IQueueLogger, QueueLogger>();
        return services;
    }
}
