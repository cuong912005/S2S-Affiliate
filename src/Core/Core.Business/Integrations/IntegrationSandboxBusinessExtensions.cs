using Microsoft.Extensions.DependencyInjection;
using S2S.Core.DataAccess.Repositories.Integrations;

namespace S2S.Core.Business.Integrations;

public static class IntegrationSandboxBusinessExtensions
{
    public static IServiceCollection AddIntegrationSandboxBusiness(this IServiceCollection services)
    {
        services.AddIntegrationSandboxDataAccess();
        services.AddScoped<IIntegrationSandboxBusiness, IntegrationSandboxBusiness>();
        services.AddScoped<IPostbackAttemptWriter, PostbackAttemptWriter>();
        return services;
    }
}
