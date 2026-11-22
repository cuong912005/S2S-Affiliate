using Microsoft.Extensions.DependencyInjection;

namespace S2S.Core.DataAccess.Repositories.Integrations;

public static class IntegrationSandboxDataAccessExtensions
{
    // Tách hợp đồng lưu dữ liệu thử để nghiệp vụ sandbox không ghi qua repository đơn thật.
    public static IServiceCollection AddIntegrationSandboxDataAccess(this IServiceCollection services) =>
        services.AddScoped<IIntegrationSandboxRepository, IntegrationSandboxRepository>();
}
