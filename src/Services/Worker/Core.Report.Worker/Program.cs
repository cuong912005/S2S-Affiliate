using Core.Report.Worker;
using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;
using S2S.Core.Business.Reports;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddCoreDataAccess();
builder.Services.AddReportCsvExport();
builder.Services.AddHostedService<ReportExportRecoveryWorker>();
builder.Services.AddScoped<IEventHandler<ConversionChangedEvent>, ConversionChangedReportHandler>();
builder.Services.AddScoped<IEventHandler<FraudEvaluatedEvent>, FraudEvaluatedHandler>();

var kafkaBootstrapServers = builder.Configuration["Kafka:BootstrapServers"];
if (!string.IsNullOrWhiteSpace(kafkaBootstrapServers))
{
    builder.Services.AddSingleton<IConsumer<string, string>>(_ =>
        new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = kafkaBootstrapServers,
            GroupId = "s2s-core-report-conversion-projection",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }, builder.Configuration)).Build());
    builder.Services.AddHostedService<ConversionReportWorker>();
    builder.Services.AddHostedService<ReportExportWorker>();
    builder.Services.AddSingleton<FraudResultConsumer>();
    builder.Services.AddHostedService<FraudResultWorker>();
}

var host = builder.Build();
host.Run();
