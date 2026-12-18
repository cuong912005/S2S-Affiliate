using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Core.Export.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using S2S.Contracts.Events;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ReportKafkaConsumerTests : PartnerApiFixture
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string Bootstrap => Environment.GetEnvironmentVariable("INTEGRATION_KAFKA") ?? "localhost:29093";

    private async Task<Guid> ExportAsync()
    {
        var date = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/reports/export", new
        { reportType = "publisher:earnings", format = "csv", range = new { fromDate = date.AddDays(-1), toDate = date.AddDays(1) } }, Publisher, SystemRole.Publisher));
        return result.GetProperty("taskId").GetGuid();
    }

    internal static async Task EnsureTopicsAsync()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Bootstrap }).Build();
        try
        {
            await admin.CreateTopicsAsync(new[] { KafkaTopics.ReportExportRequested, KafkaTopics.ReportExportRetry, KafkaTopics.ReportExportDeadLetter }
                .Select(name => new TopicSpecification { Name = name, NumPartitions = 2, ReplicationFactor = 1 }));
        }
        catch (CreateTopicsException error) when (error.Results.All(r => r.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists)) { }
    }

    private static IProducer<string, string> Producer() => new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = Bootstrap, EnableIdempotence = true }).Build();
    private static IConsumer<string, string> Observer(string group) => new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = Bootstrap, GroupId = group, EnableAutoCommit = false }).Build();
    private static async Task<long> CommittedAsync(IConsumer<string, string> observer, TopicPartition partition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try { return observer.Committed(new[] { partition }, TimeSpan.FromSeconds(5))[0].Offset.Value; }
            // Việc tìm bộ điều phối nhóm có thể thất bại tạm thời khi broker hoặc nhóm mới khởi động.
            catch (KafkaException error) when ((int)error.Error.Code is 14 or 15 or 16 && DateTime.UtcNow < deadline)
            { await Task.Delay(100); }
        }
    }
    private static async Task WaitAsync(Func<Task<bool>> predicate, string label)
    {
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < deadline) { if (await predicate()) return; await Task.Delay(100); }
        Assert.Fail(label + " timed out");
    }
    private Task<int> StatusAsync(Guid task) => Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task });

    private async Task<WorkerHost> StartWorkerAsync(string group, IObjectStorage? storage = null)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Db);
        services.AddSingleton(Services.GetRequiredService<IUnitOfWorkFactory>());
        services.AddScoped<IOutboxMessageRepository, OutboxMessageRepository>();
        services.AddSingleton(storage ?? Services.GetRequiredService<IObjectStorage>());
        services.AddReportCsvExport();
        var provider = services.BuildServiceProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Kafka:BootstrapServers"] = Bootstrap, ["Kafka:ReportExportGroupId"] = group }).Build();
        var worker = new ReportExportWorker(provider.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<ReportExportWorker>.Instance);
        await worker.StartAsync(default);
        return new(worker, provider);
    }

    [Fact]
    public async Task BusyLeaseStaysUncommittedOtherPartitionProgressesAndRestartReplays()
    {
        await EnsureTopicsAsync();
        var task = await ExportAsync();
        await using var scope = Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
        var old = (await repo.ClaimDeliveryAsync(new(task))).Job!;
        var queued = await ExportAsync();
        var group = "report-restart-" + Guid.NewGuid().ToString("N");
        using var producer = Producer();
        using var observer = Observer(group);
        var sentinel = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = "sentinel", Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(Guid.NewGuid()), Json) });
        await using (var host = await StartWorkerAsync(group))
        {
            await WaitAsync(async () => await CommittedAsync(observer, sentinel.TopicPartition) > sentinel.Offset.Value, "consumer initial assignment");
            var busy = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = task.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(task), Json) });
            await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = queued.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(queued), Json) });
            var other = await ExportAsync();
            await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 1), new Message<string, string> { Key = other.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(other), Json) });
            await WaitAsync(async () => await StatusAsync(other) == 3, "unrelated partition while first lease is busy");
            Assert.True(await CommittedAsync(observer, busy.TopicPartition) <= busy.Offset.Value);
            Assert.Equal(2, await StatusAsync(task));
            Assert.Equal(1, await StatusAsync(queued));
        }
        await Db.ExecuteCommandAsync("update report_exports set lease_until=now()-interval '1 second' where task_id=@task", new { task });
        await using (var host = await StartWorkerAsync(group))
        {
            await WaitAsync(async () => await StatusAsync(task) == 3, "restart redelivery after lease expiry");
            await WaitAsync(async () => await StatusAsync(queued) == 3, "next record from the same partition after restart");
            Assert.Equal(2, (await repo.GetAsync(task))!.Attempt);
            Assert.False(await repo.CompleteAsync(task, old.LeaseToken!.Value, "stale.csv", 1, default));
            await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = task.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(task), Json) });
            var end = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = "end", Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(Guid.NewGuid()), Json) });
            await WaitAsync(async () => await CommittedAsync(observer, end.TopicPartition) > end.Offset.Value, "completed duplicate acknowledgement");
            Assert.Equal(2, (await repo.GetAsync(task))!.Attempt);
        }
    }

    [Fact]
    public async Task StoppingWorkerDuringUploadKeepsOffsetUncommittedAndRestartCompletes()
    {
        await EnsureTopicsAsync();
        var task = await ExportAsync();
        var group = "report-upload-restart-" + Guid.NewGuid().ToString("N");
        var blocked = new BlockedUploadStorage(Services.GetRequiredService<IObjectStorage>());
        using var producer = Producer();
        using var observer = Observer(group);
        DeliveryResult<string, string> record;
        Guid token;
        await using (var host = await StartWorkerAsync(group, blocked))
        {
            record = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string>
            { Key = task.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(task), Json) });
            await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            token = await Db.QuerySingleAsync<Guid>("select lease_token from report_exports where task_id=@task", new { task });
        }
        Assert.Equal(2, await StatusAsync(task));
        Assert.True(await CommittedAsync(observer, record.TopicPartition) <= record.Offset.Value);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where message_key=@key and topic='report.export.retry'", new { key = task.ToString() }));
        await Db.ExecuteCommandAsync("update report_exports set lease_until=now()-interval '1 second' where task_id=@task", new { task });
        await using (var host = await StartWorkerAsync(group))
        {
            await WaitAsync(async () => await StatusAsync(task) == 3, "restart after interrupted upload");
            await WaitAsync(async () => await CommittedAsync(observer, record.TopicPartition) > record.Offset.Value, "offset after successful restarted upload");
            await using var scope = Services.CreateAsyncScope();
            var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
            Assert.Equal(2, (await repo.GetAsync(task))!.Attempt);
            Assert.False(await repo.CompleteAsync(task, token, "old-worker.csv", 1, default));
            var file = await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: Publisher, role: SystemRole.Publisher);
            Assert.True(file.IsSuccessStatusCode);
            Assert.Contains("reportType,asOf,timezone", await file.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task RetryTopicRunsBoundedlyThenManualRetryPublishesFreshRequest()
    {
        await EnsureTopicsAsync();
        var task = await ExportAsync();
        var storage = new ReportKafkaRetryTests.UploadStorage(Services.GetRequiredService<IObjectStorage>()) { FailUploads = true };
        var group = "report-retry-" + Guid.NewGuid().ToString("N");
        using var producer = Producer();
        using var observer = Observer(group);
        await using var host = await StartWorkerAsync(group, storage);
        await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = task.ToString(), Value = JsonSerializer.Serialize(new ReportExportDeliveryEvent(task), Json) });
        for (var sequence = 1; sequence <= 2; sequence++)
        {
            await WaitAsync(async () => await Db.QuerySingleAsync<int>("select delivery_sequence from report_exports where task_id=@task", new { task }) == sequence, "durable retry event");
            var payload = (await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where message_key=@key and topic='report.export.retry' and (payload_json::jsonb->>'sequence')::int=@sequence", new { key = task.ToString(), sequence }))!;
            if (sequence == 2) await Db.ExecuteCommandAsync("update report_exports set next_attempt_at=now() where task_id=@task", new { task });
            var retry = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRetry, 0), new Message<string, string> { Key = task.ToString(), Value = payload });
            if (sequence == 1)
            {
                await Task.Delay(1000);
                Assert.True(await CommittedAsync(observer, retry.TopicPartition) <= retry.Offset.Value);
                Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
            }
        }
        await WaitAsync(async () => await StatusAsync(task) == 4, "three attempts exhausted");
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where message_key=@key and topic='report.export.dead-letter'", new { key = task.ToString() }));
        storage.FailUploads = false;
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/reports/export-tasks/{task}/retry", new { }, Publisher, SystemRole.Publisher));
        var fresh = (await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where message_key=@key and topic='report.export.requested' order by created_at desc limit 1", new { key = task.ToString() }))!;
        await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = task.ToString(), Value = fresh });
        await WaitAsync(async () => await StatusAsync(task) == 3, "manual retry completion from Kafka");
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
    }

    [Fact]
    public async Task MalformedKafkaRecordGetsSanitizedDlqBeforeOffsetCommit()
    {
        await EnsureTopicsAsync();
        var group = "report-invalid-" + Guid.NewGuid().ToString("N");
        using var producer = Producer();
        using var observer = Observer(group);
        await using var host = await StartWorkerAsync(group);
        var raw = "{malformed-" + Guid.NewGuid().ToString("N");
        var result = await producer.ProduceAsync(new TopicPartition(KafkaTopics.ReportExportRequested, 0), new Message<string, string> { Key = "invalid", Value = raw });
        await WaitAsync(async () => await CommittedAsync(observer, result.TopicPartition) > result.Offset.Value, "malformed envelope acknowledgement");
        var payload = await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where topic='report.export.dead-letter' and message_key=@source", new { source = result.TopicPartitionOffset.ToString() });
        Assert.NotNull(payload);
        Assert.DoesNotContain(raw, payload);
        Assert.Contains("payloadSha256", payload);
    }

    private sealed class BlockedUploadStorage(IObjectStorage inner) : IObjectStorage
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task UploadAsync(string key, Stream stream, string? type, CancellationToken ct = default)
        { Entered.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
        public Task DeleteAsync(string key, CancellationToken ct = default) => inner.DeleteAsync(key, ct);
        public Task<string> CreateUploadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => inner.CreateUploadUrlAsync(key, life, ct);
        public Task<string> CreateDownloadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => inner.CreateDownloadUrlAsync(key, life, ct);
        public Task<ObjectMetadata?> HeadAsync(string key, CancellationToken ct = default) => inner.HeadAsync(key, ct);
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => inner.OpenReadAsync(key, ct);
    }

    private sealed class WorkerHost(ReportExportWorker worker, ServiceProvider provider) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await worker.StopAsync(timeout.Token);
            worker.Dispose();
            await provider.DisposeAsync();
        }
    }
}
