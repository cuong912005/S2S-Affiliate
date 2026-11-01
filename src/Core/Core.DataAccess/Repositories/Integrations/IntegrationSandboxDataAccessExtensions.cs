using Microsoft.Extensions.DependencyInjection;

namespace S2S.Core.DataAccess.Repositories.Integrations;

public static class IntegrationSandboxDataAccessExtensions
{
    public static IServiceCollection AddIntegrationSandboxDataAccess(this IServiceCollection services) =>
        services.AddScoped<IIntegrationSandboxRepository, IntegrationSandboxRepository>();
}
