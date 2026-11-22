using Microsoft.Extensions.DependencyInjection;

namespace S2S.Infrastructure.Health;

public static class HealthCheckExtensions
{
    // Đăng ký kiểm tra sức khỏe chung để các host cung cấp cùng điểm kiểm tra vận hành.
    public static IServiceCollection AddS2SHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks();
        return services;
    }
}
