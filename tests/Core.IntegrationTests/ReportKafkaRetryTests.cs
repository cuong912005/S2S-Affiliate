using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using S2S.Contracts.Events;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class ReportKafkaRetryTests : PartnerApiFixture
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<Guid> ExportAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/reports/export", new
        { reportType = "publisher:earnings", format = "csv", range = new { fromDate = today.AddDays(-1), toDate = today.AddDays(1) } }, Publisher, SystemRole.Publisher));
        return result.GetProperty("taskId").GetGuid();
    }

    private async Task<DateTime?> ProcessAsync(ReportExportDeliveryEvent message, bool failUpload = false)
    {
        await using var scope = Services.CreateAsyncScope();
        var processor = new ReportCsvExportProcessor(scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>(),
            scope.ServiceProvider.GetRequiredService<ReportExportDataRepository>(),
            new UploadStorage(scope.ServiceProvider.GetRequiredService<IObjectStorage>()) { FailUploads = failUpload },
            NullLogger<ReportCsvExportProcessor>.Instance);
        return await processor.ProcessDeliveryAsync(message);
    }

    private async Task<ReportExportDeliveryEvent> LastRetryAsync(Guid task) => JsonSerializer.Deserialize<ReportExportDeliveryEvent>(
        (await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where message_key=@key and topic=@topic order by created_at desc limit 1",
            new { key = task.ToString(), topic = KafkaTopics.ReportExportRetry }))!, Json)!;

    [Fact]
    public async Task FailureEnqueuesRetryWithBackoffAndOldDeliveryCannotClaimAgain()
    {
        var task = await ExportAsync();
        Assert.Null(await ProcessAsync(new(task), true));
        var retry = await LastRetryAsync(task);
        Assert.Equal(task, retry.RunId);
        Assert.Equal(1, retry.Sequence);
        Assert.True(retry.NotBefore > DateTime.UtcNow.AddSeconds(7));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
        Assert.Null(await ProcessAsync(new(task), true));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
        Assert.NotNull(await ProcessAsync(retry, true));
        await Db.ExecuteCommandAsync("update report_exports set next_attempt_at=now() where task_id=@task", new { task });
        await ProcessAsync(retry, true);
        var second = await LastRetryAsync(task);
        Assert.Equal(2, second.Sequence);
        Assert.True(second.NotBefore > DateTime.UtcNow.AddSeconds(27));
        await Db.ExecuteCommandAsync("update report_exports set next_attempt_at=now() where task_id=@task", new { task });
        await ProcessAsync(second, true);
        Assert.Equal(4, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where message_key=@key and topic=@topic", new { key = task.ToString(), topic = KafkaTopics.ReportExportDeadLetter }));
        await ProcessAsync(second, true);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where message_key=@key and topic=@topic", new { key = task.ToString(), topic = KafkaTopics.ReportExportDeadLetter }));
    }

    [Fact]
    public async Task ManualRetryEnqueuesNewRunAndIgnoresAllOldRunMessages()
    {
        var task = await ExportAsync();
        await using var scope = Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
        var claimed = (await repo.ClaimDeliveryAsync(new(task))).Job!;
        await repo.FailAsync(task, claimed.LeaseToken!.Value, "test_permanent", default, permanent: true);
        var before = (await repo.GetAsync(task))!;
        var response = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/reports/export-tasks/{task}/retry", new { }, Publisher, SystemRole.Publisher));
        Assert.Equal(task, response.GetProperty("taskId").GetGuid());
        var after = (await repo.GetAsync(task))!;
        Assert.NotEqual(before.RunId, after.RunId);
        Assert.Equal(before.AsOf, after.AsOf);
        Assert.Equal(0, after.Attempt);
        await ProcessAsync(new(task));
        await ProcessAsync(new(task, before.RunId, 1));
        Assert.Equal(0, (await repo.GetAsync(task))!.Attempt);
        var payload = await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where message_key=@key and topic=@topic order by created_at desc limit 1", new { key = task.ToString(), topic = KafkaTopics.ReportExportRequested });
        await ProcessAsync(JsonSerializer.Deserialize<ReportExportDeliveryEvent>(payload!, Json)!);
        Assert.Equal(3, (await repo.GetAsync(task))!.Status);
        Assert.Equal(1, (await repo.GetAsync(task))!.Attempt);
    }

    [Fact]
    public async Task RetryOutboxFailureRollsBackTransitionAndKeepsKafkaDeliveryReplayable()
    {
        var task = await ExportAsync();
        await Db.ExecuteScriptAsync("""
            create function reject_retry_outbox() returns trigger language plpgsql as $$ begin
              if new.topic='report.export.retry' then raise exception 'retry outbox unavailable'; end if;
              return new; end $$;
            create trigger reject_retry_outbox before insert on outbox_messages for each row execute function reject_retry_outbox();
            """);
        await Assert.ThrowsAnyAsync<Exception>(() => ProcessAsync(new(task), true));
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select delivery_sequence from report_exports where task_id=@task", new { task }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='report.export.retry'"));
        await Db.ExecuteCommandAsync("drop trigger reject_retry_outbox on outbox_messages; update report_exports set lease_until=now()-interval '1 second' where task_id=@task", new { task });
        await ProcessAsync(new(task));
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
    }

    [Fact]
    public async Task ManualRetryAndItsOutboxEventRollBackTogether()
    {
        var task = await ExportAsync();
        await using var scope = Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
        var job = (await repo.ClaimAsync(task))!;
        await repo.FailAsync(task, job.LeaseToken!.Value, "test_permanent", default, permanent: true);
        await Db.ExecuteScriptAsync("""
            create function reject_manual_retry() returns trigger language plpgsql as $$ begin
              if new.topic='report.export.requested' then raise exception 'manual retry outbox unavailable'; end if;
              return new; end $$;
            create trigger reject_manual_retry before insert on outbox_messages for each row execute function reject_manual_retry();
            """);
        await Assert.ThrowsAnyAsync<Exception>(() => repo.RetryAsync(task, Publisher, default));
        var unchanged = (await repo.GetAsync(task))!;
        Assert.Equal(4, unchanged.Status);
        Assert.Equal(job.RunId, unchanged.RunId);
        Assert.Equal(1, unchanged.Attempt);
    }

    [Fact]
    public async Task CrashOnLastAttemptBecomesFailedAndDlqOnRedelivery()
    {
        var task = await ExportAsync();
        await using var scope = Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
        ReportExportJob? previous = null;
        for (var i = 0; i < 3; i++)
        {
            previous = (await repo.ClaimDeliveryAsync(new(task))).Job!;
            Assert.Equal(i + 1, previous.Attempt);
            Assert.NotNull((await repo.ClaimDeliveryAsync(new(task))).RetryAt);
            await Db.ExecuteCommandAsync("update report_exports set lease_until=now()-interval '1 second' where task_id=@task", new { task });
        }
        Assert.Null((await repo.ClaimDeliveryAsync(new(task))).Job);
        Assert.Equal(4, (await repo.GetAsync(task))!.Status);
        Assert.False(await repo.CompleteAsync(task, previous!.LeaseToken!.Value, "stale.csv", 1, default));
        await repo.ClaimDeliveryAsync(new(task));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='report.export.dead-letter'"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{bad-json")]
    [InlineData("{\"reportType\":\"publisher:earnings\",\"format\":\"csv\",\"range\":null}")]
    public async Task InvalidPayloadFailsPermanentlyWithoutRetryLoop(string payload)
    {
        var task = await ExportAsync();
        await Db.ExecuteCommandAsync("update async_tasks set payload_json=@payload where id=@task", new { task, payload });
        await ProcessAsync(new(task));
        Assert.Equal(4, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='report.export.retry'"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='report.export.dead-letter'"));
    }

    [Fact]
    public async Task CutoverMigrationReenqueuesLegacyPendingAndRunningOnlyOnce()
    {
        var task = await ExportAsync();
        await Db.ExecuteCommandAsync("delete from outbox_messages; alter table report_exports alter column run_id drop not null; update report_exports set run_id=null where task_id=@task; update async_tasks set status=2 where id=@task", new { task });
        var script = await File.ReadAllTextAsync(Path.Combine(Root, "deploy/database/030_report_kafka_retry.sql"));
        await Db.ExecuteScriptAsync(script);
        await Db.ExecuteScriptAsync(script);
        var payload = (await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where topic='report.export.requested'"))!;
        var message = JsonSerializer.Deserialize<ReportExportDeliveryEvent>(payload, Json)!;
        Assert.Equal(task, message.TaskId);
        Assert.Equal(task, message.RunId);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages"));
        await ProcessAsync(message);
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
    }

    internal sealed class UploadStorage(IObjectStorage inner) : IObjectStorage
    {
        public bool FailUploads { get; set; }
        public Task UploadAsync(string key, Stream stream, string? type, CancellationToken ct = default) => FailUploads ? throw new IOException("test storage outage") : inner.UploadAsync(key, stream, type, ct);
        public Task DeleteAsync(string key, CancellationToken ct = default) => inner.DeleteAsync(key, ct);
        public Task<string> CreateUploadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => inner.CreateUploadUrlAsync(key, life, ct);
        public Task<string> CreateDownloadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => inner.CreateDownloadUrlAsync(key, life, ct);
        public Task<ObjectMetadata?> HeadAsync(string key, CancellationToken ct = default) => inner.HeadAsync(key, ct);
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => inner.OpenReadAsync(key, ct);
    }
}
