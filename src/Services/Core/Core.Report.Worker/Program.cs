using Core.Report.Worker;
using S2S.Infrastructure.Logging;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddS2SLogService();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
