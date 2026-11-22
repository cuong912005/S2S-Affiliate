using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using Core.Import.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddCoreDataAccess();
builder.Services.AddSingleton<IReconciliationImportService, ReconciliationImportService>();
builder.Services.AddScoped<IEventHandler<ReconciliationReadRequestedEvent>, ReconciliationReadHandler>();
builder.Services.AddSingleton<ReconciliationMetrics>();
builder.Services.AddHostedService<ReconciliationMetricsWorker>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["Kafka:BootstrapServers"]))
{
    // Đọc tệp chạy nền riêng để tải và kiểm tra workbook lớn không chiếm request của API.
    builder.Services.AddHostedService<ReconciliationReadWorker>();
}
builder.Build().Run();
