using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using S2S.Core.Business.DependencyInjection;
using S2S.Gateway;
using S2S.Gateway.Monitoring;
using S2S.Gateway.Resilience;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Logging;
using S2S.Infrastructure.Middleware;
using S2S.Security.Authentication;
using S2S.Security.DependencyInjection;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.Configure<GatewayOptions>(builder.Configuration.GetSection("Gateway"));
var gatewayOptions = builder.Configuration.GetSection("Gateway").Get<GatewayOptions>() ?? new GatewayOptions();

builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddS2SSecurity(builder.Configuration);
builder.Services.AddCoreBusiness();
builder.Services.AddS2SJwtAuthentication(builder.Configuration);
builder.Services.AddAuthorization();
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<GatewayMetrics>();
builder.Services.AddSingleton<GatewayResilienceHandler>();
builder.Services.AddSingleton<HttpMessageInvoker>(serviceProvider => new HttpMessageInvoker(serviceProvider.GetRequiredService<GatewayResilienceHandler>(), disposeHandler: false));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        context.HttpContext.RequestServices.GetRequiredService<GatewayMetrics>().RecordThrottle();
        return ValueTask.CompletedTask;
    };
    options.AddPolicy("gateway", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.Identity?.Name ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();
app.UseS2SInfrastructure();
// Xác thực trước rate limit để giới hạn theo danh tính không dựa trên dữ liệu chưa tin cậy.
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/metrics")
    {
        await next();
        return;
    }

    var startedAt = Stopwatch.GetTimestamp();
    await next();
    var duration = Stopwatch.GetElapsedTime(startedAt).Milliseconds;
    context.RequestServices.GetRequiredService<GatewayMetrics>().RecordRequest(context.Response.StatusCode, duration);
});

// Xuất số liệu giám sát của gateway theo định dạng Prometheus.
app.MapGet("/metrics", (GatewayMetrics metrics) => Results.Text(metrics.ToPrometheus(), "text/plain; version=0.0.4"));
// Trả trạng thái hoạt động của gateway.
app.MapHealthChecks("/health");

MapProxy(app, "/api/v1/auth/login", $"{gatewayOptions.ManagementUrl.TrimEnd('/')}/api/v1/auth/login", "login", false);
MapProxy(app, "/api/v1/auth/captcha", $"{gatewayOptions.ManagementUrl.TrimEnd('/')}/api/v1/auth/captcha", "gateway", false);
MapProxy(app, "/api/v1/auth/refresh", $"{gatewayOptions.ManagementUrl.TrimEnd('/')}/api/v1/auth/refresh", "login", false);
// Management phân quyền các endpoint OAuth. Các endpoint start, callback và exchange phải truy cập được trước khi đăng nhập.
MapProxy(app, "/api/v1/auth/oauth", $"{gatewayOptions.ManagementUrl.TrimEnd('/')}/api/v1/auth/oauth", "login", false);
MapProxy(app, "/api/v1/auth", $"{gatewayOptions.ManagementUrl.TrimEnd('/')}/api/v1/auth", "gateway", true);
MapProxy(app, "/management", gatewayOptions.ManagementUrl, "gateway", true);
MapProxy(app, "/dashboard", gatewayOptions.DashboardUrl, "gateway", true);
MapProxy(app, "/tracking", gatewayOptions.TrackingUrl, "gateway", false);
MapProxy(app, "/postback", gatewayOptions.PostbackUrl, "gateway", false);
MapProxy(app, "/fraud", gatewayOptions.FraudUrl, "gateway", true);
MapProxy(app, "/notifications", gatewayOptions.NotificationUrl, "gateway", true);

app.Run();

static void MapProxy(WebApplication app, string routePrefix, string destinationPrefix, string rateLimitPolicy, bool requiresAuthorization)
{
    var branch = app.Map($"{routePrefix}/{{**catchAll}}", async context =>
    {
        var forwarder = context.RequestServices.GetRequiredService<IHttpForwarder>();
        var client = context.RequestServices.GetRequiredService<HttpMessageInvoker>();
        context.Request.PathBase = PathString.Empty;
        context.Request.Path = context.Request.Path.Value?[routePrefix.Length..] ?? string.Empty;
        var error = await forwarder.SendAsync(context, destinationPrefix, client, ForwarderRequestConfig.Empty, HttpTransformer.Default);
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    });

    branch.RequireRateLimiting(rateLimitPolicy);
    if (requiresAuthorization)
    {
        branch.RequireAuthorization();
    }
}
