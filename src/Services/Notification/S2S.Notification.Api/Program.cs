using Confluent.Kafka;
using Npgsql;
using S2S.Infrastructure.Logging;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.Middleware;
using S2S.Notification.Api.Consumers;
using S2S.Notification.Api.Hubs;
using S2S.Notification.Api.Persistence;
using S2S.Notification.Api.Rules;
using S2S.Notification.Api.Services;
using S2S.Security.Authentication;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddS2SNLog(builder.Configuration, builder.Environment.EnvironmentName);
Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;

var databaseConnection = builder.Configuration.GetConnectionString("CoreDatabase")
    ?? throw new InvalidOperationException("ConnectionStrings:CoreDatabase is required.");
builder.Services.AddSingleton(NpgsqlDataSource.Create(databaseConnection));
// Repository không giữ trạng thái, dùng chung nguồn dữ liệu an toàn giữa các luồng và mở một kết nối cho mỗi thao tác.
builder.Services.AddSingleton<NotificationRepository>();
builder.Services.AddSingleton<NotificationRuleCatalog>();
builder.Services.AddSingleton<NotificationRuleEvaluator>();
builder.Services.AddSingleton<NotificationTemplateRenderer>();
builder.Services.AddSingleton<NotificationProcessor>();

builder.Services.AddS2SJwtAuthentication(builder.Configuration);
builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddHealthChecks();

var signalR = builder.Services.AddSignalR();
var redisConnection = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    signalR.AddStackExchangeRedis(redisConnection);
}

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    }
}));

var kafkaBootstrapServers = builder.Configuration["Kafka:BootstrapServers"];
if (!string.IsNullOrWhiteSpace(kafkaBootstrapServers))
{
    builder.Services.AddSingleton<IConsumer<string, string>>(_ =>
        new ConsumerBuilder<string, string>(KafkaSecurityConfig.Apply(new ConsumerConfig
        {
            BootstrapServers = kafkaBootstrapServers,
            GroupId = "s2s-notification-service-v1",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }, builder.Configuration)).Build());
    builder.Services.AddSingleton<IProducer<string, string>>(_ =>
        new ProducerBuilder<string, string>(KafkaSecurityConfig.Apply(new ProducerConfig
        {
            BootstrapServers = kafkaBootstrapServers,
            Acks = Acks.All
        }, builder.Configuration)).Build());
    builder.Services.AddHostedService<NotificationConsumerWorker>();
}

var app = builder.Build();
app.UseS2SInfrastructure();
app.UseCors();
// SignalR và HTTP dùng cùng xác thực để thông báo chỉ tới đúng người sở hữu phiên.
app.UseAuthentication();
app.UseAuthorization();
// Trả trạng thái hoạt động của Notification API.
app.MapHealthChecks("/health");
app.MapControllers();
// Mở kết nối SignalR để gửi cập nhật thông báo cho người nhận.
app.MapHub<NotificationHub>("/hubs/notifications", options =>
{
    options.CloseOnAuthenticationExpiration = true;
}).RequireAuthorization();

app.Run();

public partial class Program;
