using S2S.Core.Business.DependencyInjection;
using S2S.Core.Business.Integrations;
using S2S.Core.Business.Disputes;
using S2S.Core.Management.Api.Workers;
using S2S.Core.Business.Tracking;
using S2S.Core.Dictionary.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Logging;
using S2S.Infrastructure.Middleware;
using S2S.Security.Authentication;
using S2S.Security.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);

builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());
});
builder.Services.AddOpenApi();
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddS2SSecurity(builder.Configuration);
builder.Services.Configure<TrackingOptions>(builder.Configuration.GetSection("Tracking"));
builder.Services.AddCoreBusiness();
builder.Services.AddHostedService<IntegrationRetentionService>();
builder.Services.AddHostedService<DisputeDeadlineService>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["Kafka:BootstrapServers"]))
{
    builder.Services.AddSingleton<FraudReviewCommandConsumer>();
    builder.Services.AddHostedService<FraudReviewCommandWorker>();
}
builder.Services.AddCoreDictionary();

builder.Services.AddS2SJwtAuthentication(builder.Configuration);

builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseS2SInfrastructure();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/api/v1/system/health");

app.Run();
