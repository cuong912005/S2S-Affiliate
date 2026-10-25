using S2S.Contracts.Events;
using S2S.Core.Business.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using S2S.Security.DependencyInjection;
using Core.Reconciliation.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddS2SSecurity(builder.Configuration);
builder.Services.AddCoreBusiness();
builder.Services.AddScoped<IEventHandler<ReconciliationReadRequestedEvent>, ReconciliationReadHandler>();
builder.Services.AddScoped<IEventHandler<ReconciliationCompareRequestedEvent>, ReconciliationCompareHandler>();
builder.Services.AddSingleton<ReconciliationMetrics>();
builder.Services.AddHostedService<ReconciliationMetricsWorker>();
builder.Services.AddHostedService<ReconciliationRetentionWorker>();
builder.Services.AddHostedService<ReconciliationLeaseWorker>();
var bootstrap = builder.Configuration["Kafka:BootstrapServers"];
if (!string.IsNullOrWhiteSpace(bootstrap))
{
    builder.Services.AddHostedService<ReconciliationReadWorker>();
    builder.Services.AddHostedService<ReconciliationCompareWorker>();
}
builder.Build().Run();
