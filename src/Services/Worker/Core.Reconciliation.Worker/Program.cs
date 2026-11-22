using S2S.Contracts.Events;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using Core.Reconciliation.Worker;
using S2S.Core.Business.Reconciliations;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddCoreDataAccess();
builder.Services.AddScoped<IEventHandler<ReconciliationCompareRequestedEvent>, ReconciliationCompareHandler>();
builder.Services.AddSingleton<ReconciliationMetrics>();
builder.Services.AddHostedService<ReconciliationMetricsWorker>();
builder.Services.AddHostedService<ReconciliationRetentionWorker>();
// Theo dõi lease độc lập với consumer để phát hiện cả job có worker đã dừng đột ngột.
builder.Services.AddHostedService<ReconciliationLeaseWorker>();
var bootstrap = builder.Configuration["Kafka:BootstrapServers"];
if (!string.IsNullOrWhiteSpace(bootstrap))
{
    builder.Services.AddHostedService<ReconciliationCompareWorker>();
}
builder.Build().Run();
