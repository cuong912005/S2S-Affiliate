using System.Text.Json;
using Confluent.Kafka;
using Core.Export.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using S2S.Contracts.Reports;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.DependencyInjection;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Events;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ReportKafkaOutboxCdcTests
{
    [Fact]
    public async Task ActualOutboxCdcRetriesToDlqAndManualRetryCompletesWithoutDbSweep()
    {
        await ReportKafkaConsumerTests.EnsureTopicsAsync();
        var storageRoot = Path.Combine(Path.GetTempPath(), "report-cdc-" + Guid.NewGuid().ToString("N"));
        var kafka = Environment.GetEnvironmentVariable("INTEGRATION_KAFKA") ?? "localhost:29093";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CoreDatabase"] = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB") ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password",
            ["Kafka:BootstrapServers"] = kafka,
            ["Kafka:ReportExportGroupId"] = "report-cdc-" + Guid.NewGuid().ToString("N"),
            ["ObjectStorage:Root"] = storageRoot
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddS2SInfrastructure(config);
        services.AddCoreDataAccess();
        services.AddReportCsvExport();
        services.AddSingleton<IUserContext>(new ExportActor());
        var storage = new ReportKafkaRetryTests.UploadStorage(new FileObjectStorage(config)) { FailUploads = true };
        services.AddSingleton<IObjectStorage>(storage);
        await using var provider = services.BuildServiceProvider();
        using var worker = new ReportExportWorker(provider.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<ReportExportWorker>.Instance);
        using var dlq = new ConsumerBuilder<string, string>(new ConsumerConfig
        { BootstrapServers = kafka, GroupId = "report-dlq-" + Guid.NewGuid().ToString("N"), AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false }).Build();
        dlq.Subscribe(KafkaTopics.ReportExportDeadLetter);
        await worker.StartAsync(default);
        try
        {
            await using var scope = provider.CreateAsyncScope();
            var business = scope.ServiceProvider.GetRequiredService<ReportCsvExportBusiness>();
            var db = scope.ServiceProvider.GetRequiredService<IDbExecutor>();
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var task = await business.CreateAsync(new ExportReportRequest("publisher:earnings", new(today, today), "csv"), default);
            var persistedAsOf = (await business.GetAsync(task.TaskId, default))!.AsOf;
            await WaitAsync(async () => await db.QuerySingleAsync<int>("select status from async_tasks where id=@id", new { id = task.TaskId }) == 4);
            Assert.Equal(3, await db.QuerySingleAsync<int>("select attempt from async_tasks where id=@id", new { id = task.TaskId }));
            Assert.Equal(2, await db.QuerySingleAsync<int>("select count(*) from outbox_messages where message_key=@key and topic='report.export.retry'", new { key = task.TaskId.ToString() }));
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                while (true)
                {
                    var record = dlq.Consume(deadline.Token);
                    if (record.Message.Key != task.TaskId.ToString()) continue;
                    using var json = JsonDocument.Parse(record.Message.Value);
                    var id = await db.QuerySingleAsync<Guid>("select id from outbox_messages where message_key=@key and topic='report.export.dead-letter'", new { key = task.TaskId.ToString() });
                    Assert.Equal(id, json.RootElement.GetProperty("eventId").GetGuid());
                    Assert.Equal(3, json.RootElement.GetProperty("attempts").GetInt32());
                    break;
                }
            }
            storage.FailUploads = false;
            await business.RetryAsync(task.TaskId, default);
            await WaitAsync(async () => await db.QuerySingleAsync<int>("select status from async_tasks where id=@id", new { id = task.TaskId }) == 3);
            var state = (await business.GetAsync(task.TaskId, default))!;
            Assert.Equal(1, state.Attempt);
            Assert.Equal(persistedAsOf, state.AsOf);
            var file = await business.DownloadAsync(task.TaskId, default);
            using var reader = new StreamReader(file.Content);
            Assert.Contains("reportType,asOf,timezone", await reader.ReadToEndAsync());
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await worker.StopAsync(stop.Token);
            dlq.Close();
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    private static async Task WaitAsync(Func<Task<bool>> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(100);
        while (DateTime.UtcNow < deadline) { if (await predicate()) return; await Task.Delay(200); }
        Assert.Fail("CDC report workflow timed out");
    }

    private sealed class ExportActor : IUserContext
    {
        public Guid? UserId { get; } = Guid.NewGuid();
        public string? Email => null;
        public string Role => "Publisher";
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string> { S2S.SharedKernel.Authorization.Permissions.Reports.Export, S2S.SharedKernel.Authorization.Permissions.Reports.Publisher };
        public string? IpAddress => null;
        public string? UserAgent => null;
        public string CorrelationId { get; } = "report-cdc-" + Guid.NewGuid().ToString("N");
    }
}
