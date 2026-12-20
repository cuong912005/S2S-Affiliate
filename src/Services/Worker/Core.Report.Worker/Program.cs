using Core.Report.Worker;
using Confluent.Kafka;
using S2S.Contracts.Events;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SInfrastructure(builder.Configuration);
builder.Services.AddCoreDataAccess();
builder.Services.AddScoped<IEventHandler<ConversionChangedEvent>, ConversionChangedReportHandler>();
builder.Services.AddScoped<IEventHandler<FraudEvaluatedEvent>, FraudEvaluatedHandler>();
builder.Services.AddHostedService<ReportProjectionWorker>();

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
    // Kafka thay đổi đơn yêu cầu chiếu lại qua hàng đợi bền vững.
    builder.Services.AddHostedService<ConversionReportWorker>();
    builder.Services.AddSingleton<FraudResultConsumer>();
    builder.Services.AddHostedService<FraudResultWorker>();
}

var host = builder.Build();
host.Run();
