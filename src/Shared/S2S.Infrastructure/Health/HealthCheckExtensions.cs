using Microsoft.Extensions.DependencyInjection;

namespace S2S.Infrastructure.Health;

public static class HealthCheckExtensions
{
    public static IServiceCollection AddS2SHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks();
        return services;
    }
}
