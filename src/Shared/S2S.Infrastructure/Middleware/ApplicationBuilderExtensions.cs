using Microsoft.AspNetCore.Builder;

namespace S2S.Infrastructure.Middleware;

public static class ApplicationBuilderExtensions
{
    // Đặt correlation trước bộ bắt lỗi để mọi phản hồi lỗi đều có mã truy vết.
    public static IApplicationBuilder UseS2SInfrastructure(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        return app;
    }
}
