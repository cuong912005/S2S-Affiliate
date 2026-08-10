using Microsoft.AspNetCore.Builder;

namespace S2S.Infrastructure.Middleware;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseS2SInfrastructure(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        return app;
    }
}
