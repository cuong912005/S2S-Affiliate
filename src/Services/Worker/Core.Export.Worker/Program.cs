using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using Core.Export.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddCoreDataAccess();
builder.Services.AddScoped<S2S.Core.DataAccess.Repositories.Reporting.ReportCsvExportRepository>();
builder.Services.AddScoped<S2S.Core.DataAccess.Repositories.Reporting.ReportExportDataRepository>();
builder.Services.AddScoped<S2S.Core.Business.Reports.ReportCsvExportProcessor>();
builder.Services.AddScoped<IEventHandler<ReconciliationExportRequestedEvent>, ReconciliationExportHandler>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["Kafka:BootstrapServers"]))
{
    // Tách consumer xuất báo cáo và đối soát để mỗi loại job có luồng nhận và retry riêng.
    builder.Services.AddHostedService<ReportExportWorker>();
    builder.Services.AddHostedService<ReconciliationExportWorker>();
}
builder.Build().Run();
