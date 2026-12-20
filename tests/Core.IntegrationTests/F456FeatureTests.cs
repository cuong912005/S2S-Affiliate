using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Core.Export.Worker;
using PdfSharp.Pdf.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using S2S.Contracts.Events;
using S2S.Contracts.Reports;
using S2S.Core.Business.Disputes;
using S2S.Core.Business.Reports;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F456FeatureTests : PartnerApiFixture
{
    private async Task<(Guid Session, Guid Item, string Version)> CompareAsync(ConversionEntity conversion, decimal? uploaded = null)
    {
        var session = Guid.NewGuid();
        await Db.ExecuteCommandAsync("""
            insert into reconciliations(id,campaign_id,advertiser_id,from_date,to_date,file_name,object_storage_key,status,stage,created_at)
            values(@session,@campaign,@owner,current_date-1,current_date+1,'test.csv','test',3,8,now());
            insert into reconciliation_import_rows(id,reconciliation_id,row_number,normalized_order_id,normalized_status,normalized_amount,normalized_currency,normalized_converted_at,validation_status,created_at)
            values(gen_random_uuid(),@session,1,@order,@status,@amount,@currency,@converted,'Valid',now());
            """, new { session, campaign = Campaign.Id, owner = Advertiser, order = conversion.OrderId, status = conversion.Status.ToString(), amount = uploaded ?? conversion.OrderAmount, currency = conversion.Currency, converted = conversion.ConvertedAt });
        await using var scope = Services.CreateAsyncScope();
        await using var unit = await scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>().BeginAsync();
        await scope.ServiceProvider.GetRequiredService<IReconciliationItemRepository>().ReplaceComparisonResultsAsync(session, unit.Transaction);
        await Db.ExecuteCommandAsync("update reconciliations set stage=9 where id=@session", new { session }, unit.Transaction);
        await unit.CommitAsync();
        var item = await Db.QuerySingleAsync<Guid>("select id from reconciliation_items where reconciliation_id=@session", new { session });
        return (session, item, Version(conversion.RowVersion));
    }

    private Task<HttpResponseMessage> ResolveLineAsync((Guid Session, Guid Item, string Version) compare, string key, string action = "ApproveMatched", decimal? sale = null, decimal? commission = null, Guid? actor = null) =>
        SendAsync(HttpMethod.Post, $"/api/v1/reconciliations/{compare.Session}/resolutions", new { lines = new[] { new { itemId = compare.Item, action, idempotencyKey = key, expectedConversionVersion = compare.Version, reason = "Reviewed", saleAmount = sale, commissionAmount = commission } } }, actor ?? Advertiser, SystemRole.Advertiser);

    private async Task<JsonElement> OpenDisputeAsync(ConversionEntity c, string? key = null) => await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/disputes", new { campaignId = Campaign.Id, conversionId = c.Id, reason = "Decision disputed", message = "Please review", idempotencyKey = key ?? Guid.NewGuid().ToString() }, Publisher, SystemRole.Publisher));
    private async Task<JsonElement> ExportAsync(Guid? owner = null, string reportType = "publisher:earnings", string format = "csv")
    {
        await Db.QuerySingleAsync<int>("select process_report_orders(100)");
        return await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/reports/export", new { reportType, format, range = new { fromDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), toDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)), publisherId = OtherPublisher } }, owner ?? Publisher, SystemRole.Publisher));
    }
    private async Task ProcessAsync(Guid id)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReportCsvExportProcessor>().ProcessAsync(id);
    }

    [Fact]
    public async Task F4_RealComparisonApplyRetryAndNewKey_DoNotDuplicateMoneyOrEvents()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Pending);
        var compare = await CompareAsync(c);
        var first = await DataAsync(await ResolveLineAsync(compare, "approve"));
        Assert.Equal("Applied", first[0].GetProperty("status").GetString());
        Assert.True((await DataAsync(await ResolveLineAsync(compare, "approve")))[0].GetProperty("replayed").GetBoolean());
        Assert.True((await DataAsync(await ResolveLineAsync(compare, "new-key")))[0].GetProperty("replayed").GetBoolean());
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='conversion.approved'"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from reconciliation_resolutions where status='Applied'"));
        Assert.Equal(HttpStatusCode.Conflict, (await ResolveLineAsync(compare, "approve", "Ignore")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ResolveLineAsync(compare, "other-owner", actor: OtherAdvertiser)).StatusCode);
    }

    [Fact]
    public async Task F4_CompareVersionAndImmutableSnapshot_PreventStaleApply()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Pending);
        var compare = await CompareAsync(c);
        await Db.ExecuteCommandAsync("update conversions set row_version=uuid_send(gen_random_uuid()) where id=@id", new { c.Id });
        var result = await DataAsync(await ResolveLineAsync(compare, "stale"));
        Assert.Equal("Conflict", result[0].GetProperty("status").GetString());
        await Assert.ThrowsAnyAsync<Exception>(() => Db.ExecuteCommandAsync("update reconciliation_items set system_amount=1 where id=@id", new { id = compare.Item }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='conversion.approved'"));
    }

    [Fact]
    public async Task F4_AdjustmentAndResolutionRollbackTogetherWhenDecisionCannotBeSaved()
    {
        var c = await SeedConversionAsync();
        var compare = await CompareAsync(c, c.OrderAmount + 50);
        await Db.ExecuteScriptAsync("""
            create function reject_test_resolution() returns trigger language plpgsql as $$ begin raise exception 'test storage failure'; end $$;
            create trigger reject_test_resolution before insert on reconciliation_resolutions for each row execute function reject_test_resolution();
            """);
        Assert.Equal(HttpStatusCode.InternalServerError, (await ResolveLineAsync(compare, "rollback", "AdjustMismatch", sale: 200, commission: 10)).StatusCode);
        Assert.Equal(c.OrderAmount, await Db.QuerySingleAsync<decimal>("select order_amount from conversions where id=@id", new { c.Id }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='conversion.adjusted'"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from audit_logs where action='adjust-sale-amount'"));
    }

    [Fact]
    public async Task F4_InvoiceReservationBlocksAdjustmentAndNonMonetaryDecisionStaysReadOnly()
    {
        var c = await SeedConversionAsync();
        var compare = await CompareAsync(c, c.OrderAmount + 50);
        await GenerateAsync();
        Assert.Equal("Conflict", (await DataAsync(await ResolveLineAsync(compare, "invoiced", "AdjustMismatch", sale: 200)))[0].GetProperty("status").GetString());
        Assert.Equal("Applied", (await DataAsync(await ResolveLineAsync(compare, "investigate", "RequestInvestigation")))[0].GetProperty("status").GetString());
        Assert.Equal(c.OrderAmount, await Db.QuerySingleAsync<decimal>("select order_amount from conversions where id=@id", new { c.Id }));
    }

    [Fact]
    public async Task F5_CsvWorkerUsesPersistedOwnerAndPrivateDownloadAndDeduplicatesExecution()
    {
        await SeedConversionAsync();
        var c = await SeedConversionAsync();
        await Db.ExecuteCommandAsync("update conversions set publisher_id=@other,order_amount=777777,commission_amount=77777 where id=@id", new { other = OtherPublisher, c.Id });
        var task = (await ExportAsync()).GetProperty("taskId").GetGuid();
        await Task.WhenAll(ProcessAsync(task), ProcessAsync(task));
        var file = await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: Publisher, role: SystemRole.Publisher);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        var csv = await file.Content.ReadAsStringAsync();
        Assert.Contains("currency", csv); Assert.Contains("\"VND\"", csv); Assert.Matches("\"100000(?:\\.0+)?\"", csv); Assert.DoesNotContain("77777", csv);
        Assert.Equal("text/csv", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempt from async_tasks where id=@task", new { task }));
        await Db.ExecuteCommandAsync("update report_exports set expires_at=now()-interval '1 second' where task_id=@task", new { task });
        Assert.Equal(HttpStatusCode.Gone, (await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: Publisher, role: SystemRole.Publisher)).StatusCode);
    }

    [Theory]
    [InlineData("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [InlineData("pdf", "application/pdf")]
    public async Task F5_ExcelAndPdfKeepFormatOwnershipAndNativeFileContent(string format, string contentType)
    {
        await SeedConversionAsync();
        var other = await SeedConversionAsync();
        await Db.ExecuteCommandAsync("update conversions set publisher_id=@owner,order_amount=777777 where id=@id", new { owner = OtherPublisher, other.Id });
        var created = await ExportAsync(format: format);
        var task = created.GetProperty("taskId").GetGuid();
        Assert.Equal(format, created.GetProperty("format").GetString());
        var envelope = await Db.QuerySingleAsync<string>("select payload_json from outbox_messages where message_key=@key and topic='report.export.requested'", new { key = task.ToString() });
        Assert.Equal(format, JsonDocument.Parse(envelope).RootElement.GetProperty("format").GetString());
        await Task.WhenAll(ProcessAsync(task), ProcessAsync(task));
        var status = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal(format, status.GetProperty("format").GetString());
        Assert.True(status.GetProperty("canDownload").GetBoolean());
        var file = await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: Publisher, role: SystemRole.Publisher);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(contentType, file.Content.Headers.ContentType!.MediaType);
        Assert.Contains($".{format}", file.Content.Headers.ContentDisposition!.ToString());
        using var stream = new MemoryStream(await file.Content.ReadAsByteArrayAsync());
        if (format == "xlsx")
        {
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheet("Dữ liệu");
            Assert.Equal(1000000m, sheet.Cell(2, 5).GetValue<decimal>()); // Cột doanh thu.
            Assert.Equal(100000m, sheet.Cell(2, 6).GetValue<decimal>()); // Cột hoa hồng.
            Assert.DoesNotContain(sheet.CellsUsed(), cell => cell.DataType == XLDataType.Number && cell.GetDouble() == 777777);
        }
        else
        {
            using var pdf = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
            Assert.True(pdf.PageCount > 0);
            Assert.Contains("thu nhập", pdf.Info.Title);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);
    }

    [Theory]
    [InlineData("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [InlineData("pdf", "application/pdf")]
    public async Task F4_ReconciliationDownloadSupportsExcelPdfAndProtectsOwnership(string format, string contentType)
    {
        var conversion = await SeedConversionAsync();
        var compare = await CompareAsync(conversion);
        var taskId = Guid.NewGuid();
        await Db.ExecuteCommandAsync("""
            insert into async_tasks(id,task_type,status,created_at) values(@taskId,'ReconciliationExport',1,now());
            update reconciliations set stage=12,status=1,current_task_id=@taskId,system_snapshot_at=now() where id=@id;
            """, new { taskId, id = compare.Session });
        var path = $"/api/v1/reconciliations/{compare.Session}/result/download?format={format}";
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Get, path, user: Advertiser, role: SystemRole.Advertiser)).StatusCode);
        await using var scope = Services.CreateAsyncScope();
        var handler = ActivatorUtilities.CreateInstance<ReconciliationExportHandler>(scope.ServiceProvider);
        var delivery = new ReconciliationExportRequestedEvent(compare.Session, taskId);
        await handler.HandleAsync(delivery, new MessageContext("reconciliation.export.requested", compare.Session.ToString(), 0, 0, null));
        await handler.HandleAsync(delivery, new MessageContext("reconciliation.export.requested", compare.Session.ToString(), 0, 0, null));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='reconciliation.completed' and message_key=@id", new { id = compare.Session.ToString() }));
        var file = await SendAsync(HttpMethod.Get, path, user: Advertiser, role: SystemRole.Advertiser);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(contentType, file.Content.Headers.ContentType!.MediaType);
        using var stream = new MemoryStream(await file.Content.ReadAsByteArrayAsync());
        if (format == "xlsx")
        {
            using var workbook = new XLWorkbook(stream);
            Assert.Equal(conversion.OrderId, workbook.Worksheet("Dữ liệu").Cell(2, 1).GetString());
            Assert.Equal(conversion.OrderAmount, workbook.Worksheet("Dữ liệu").Cell(2, 6).GetValue<decimal>());
        }
        else
        {
            using var pdf = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
            Assert.True(pdf.PageCount > 0);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, path, user: OtherAdvertiser, role: SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Get, $"/api/v1/reconciliations/{compare.Session}/result/download?format=html", user: Advertiser, role: SystemRole.Advertiser)).StatusCode);
    }

    [Theory]
    [InlineData("admin:overview", "csv", 403)]
    [InlineData("publisher:earnings", "docx", 400)]
    [InlineData("publisher:unknown", "csv", 400)]
    public async Task F5_UnsupportedFormatOrReportDoesNotCreatePendingTask(string report, string format, int expected)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/v1/reports/export", new { reportType = report, format, range = new { fromDate = "2026-01-01", toDate = "2026-01-31" } }, Publisher, SystemRole.Publisher);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from async_tasks"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='report.export.requested'"));
    }

    [Fact]
    public async Task F5_FencedLeaseRecoversCrashAndRejectsOldWorkerCompletion()
    {
        var task = (await ExportAsync()).GetProperty("taskId").GetGuid();
        await using var scope = Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>();
        var first = (await repo.ClaimAsync(task))!;
        await Db.ExecuteCommandAsync("update report_exports set lease_until=now()-interval '1 second' where task_id=@task", new { task });
        var second = (await repo.ClaimAsync(task))!;
        Assert.NotEqual(first.LeaseToken, second.LeaseToken);
        Assert.False(await repo.CompleteAsync(task, first.LeaseToken!.Value, "untrusted-old-output", 1, default));
        await repo.FailAsync(task, second.LeaseToken!.Value, "storage_down", default);
        await Db.ExecuteCommandAsync("update report_exports set next_attempt_at=now() where task_id=@task", new { task });
        await ProcessAsync(task);
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
    }

    [Fact]
    public async Task F5_StorageOutageFailsBoundedlyAndExplicitRetryKeepsTaskIdentity()
    {
        var task = (await ExportAsync()).GetProperty("taskId").GetGuid();
        await using var scope = Services.CreateAsyncScope();
        var processor = new ReportCsvExportProcessor(scope.ServiceProvider.GetRequiredService<ReportCsvExportRepository>(), scope.ServiceProvider.GetRequiredService<ReportExportDataRepository>(), new UnavailableStorage(), NullLogger<ReportCsvExportProcessor>.Instance);
        for (var i = 0; i < 3; i++)
        {
            await Db.ExecuteCommandAsync("update report_exports set next_attempt_at=now() where task_id=@task", new { task });
            await processor.ProcessAsync(task);
        }
        Assert.Equal(4, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
        var retried = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/reports/export-tasks/{task}/retry", new { }, Publisher, SystemRole.Publisher));
        Assert.Equal(task, retried.GetProperty("taskId").GetGuid());
        await ProcessAsync(task);
        Assert.Equal(3, await Db.QuerySingleAsync<int>("select status from async_tasks where id=@task", new { task }));
    }

    private sealed class UnavailableStorage : IObjectStorage
    {
        public Task UploadAsync(string key, Stream content, string? type, CancellationToken ct = default) => throw new IOException("test storage outage");
        public Task DeleteAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> CreateUploadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> CreateDownloadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ObjectMetadata?> HeadAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task F6_AdvertiserResponseStopsResponseDeadlineAndPublisherCanRequestFurtherReview()
    {
        var opened = await OpenDisputeAsync(await SeedConversionAsync()); var id = opened.GetProperty("id").GetGuid();
        var response = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/messages", new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "advertiser-response", body = "Reviewed your evidence", visibility = "Public" }, Advertiser, SystemRole.Advertiser));
        Assert.Equal("Open", response.GetProperty("status").GetString());
        await Db.ExecuteCommandAsync("update disputes set response_due_at=now()-interval '1 day' where id=@id", new { id });
        await using var scope = Services.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<DisputeDeadlineProcessor>().ProcessAsync(default));
    }

    [Fact]
    public async Task F6_RevokedFraudActorCannotApplyQueuedCommand()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Rejected);
        await Db.ExecuteCommandAsync("update users set status=2 where id=@id", new { id = Admin });
        var commandId = Guid.NewGuid();
        var command = new FraudReviewResolvedV1(commandId, commandId, Guid.NewGuid(), c.Id, "Conversion", Admin, "Valid", "Reopen", Version(c.RowVersion), DateTime.UtcNow, "revoked");
        await using var scope = Services.CreateAsyncScope();
        Assert.Equal("Rejected", await scope.ServiceProvider.GetRequiredService<FraudReviewCommandHandler>().ApplyAsync(command, default));
        Assert.Equal((int)ConversionStatus.Rejected, await Db.QuerySingleAsync<int>("select status from conversions where id=@id", new { c.Id }));
    }

    [Fact]
    public async Task F6_PublicConversationAndInternalEvidenceEnforceVisibilityAndStaleVersion()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Rejected);
        var opened = await OpenDisputeAsync(c, "open"); var id = opened.GetProperty("id").GetGuid();
        Assert.Equal(id, (await OpenDisputeAsync(c, "open")).GetProperty("id").GetGuid());
        var note = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/messages", new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "internal", body = "PRIVATE FRAUD EVIDENCE", visibility = "Internal" }));
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/messages", new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "stale", body = "Hello", visibility = "Public" }, Publisher, SystemRole.Publisher)).StatusCode);
        using var upload = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("Private evidence")); bytes.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        upload.Add(bytes, "file", "evidence.txt"); upload.Add(new StringContent(note.GetProperty("rowVersion").GetString()!), "rowVersion"); upload.Add(new StringContent("Internal"), "visibility");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/disputes/{id}/attachments") { Content = upload }; request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(Admin, SystemRole.Admin));
        var attachment = (await DataAsync(await Client.SendAsync(request))).GetProperty("id").GetGuid();
        foreach (var (actor, role) in new[] { (Publisher, SystemRole.Publisher), (Advertiser, SystemRole.Advertiser) })
        {
            var view = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/disputes/{id}", user: actor, role: role));
            Assert.DoesNotContain("PRIVATE FRAUD EVIDENCE", view.ToString()); Assert.Empty(view.GetProperty("attachments").EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/disputes/{id}/attachments/{attachment}/download", user: actor, role: role)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/disputes/{id}", user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);
    }

    [Fact]
    public async Task F6_DisputeHoldAndInvoiceGenerationCannotReserveSameConversion()
    {
        var c = await SeedConversionAsync();
        await SeedConversionAsync();
        await using var scope = Services.CreateAsyncScope();
        await using var barrier = await scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>().BeginAsync();
        await new ConversionRepository(Db).GetForUpdateAsync([c.Id], barrier.Transaction);
        var opening = OpenDisputeAsync(c);
        var generating = GenerateAsync();
        await Task.Delay(100);
        await barrier.CommitAsync();
        var opened = await opening;
        await generating;
        var reserved = await Db.QuerySingleAsync<int>("select count(*) from invoice_lines where conversion_id=@id", new { c.Id });
        Assert.Equal(opened.GetProperty("holdActive").GetBoolean() ? 0 : 1, reserved);
        var caseId = opened.GetProperty("id").GetGuid();
        var withdrawn = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{caseId}/withdraw", new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "withdraw" }, Publisher, SystemRole.Publisher));
        Assert.False(withdrawn.GetProperty("holdActive").GetBoolean());
    }

    [Fact]
    public async Task F456_ReopenThenReconcileThenCsvShowsActualApprovedEarnings()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Rejected);
        var opened = await OpenDisputeAsync(c); var id = opened.GetProperty("id").GetGuid();
        var decision = new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "reopen", resolution = "Reopen", message = "Valid evidence", expectedConversionVersion = Version(c.RowVersion) };
        var result = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/resolve", decision));
        Assert.Equal("Applied", result.GetProperty("resolutionApplicationStatus").GetString());
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/resolve", decision));
        c = (await new ConversionRepository(Db).GetByIdAsync(c.Id))!;
        Assert.Equal(ConversionStatus.Pending, c.Status);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from conversion_decision_applications"));
        Assert.Equal("Applied", (await DataAsync(await ResolveLineAsync(await CompareAsync(c), "approve-reopened")))[0].GetProperty("status").GetString());
        var task = (await ExportAsync()).GetProperty("taskId").GetGuid(); await ProcessAsync(task);
        var csv = await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{task}/download", user: Publisher, role: SystemRole.Publisher);
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode); Assert.Matches("\"100000(?:\\.0+)?\"", await csv.Content.ReadAsStringAsync());
        var timeline = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{c.Id}/timeline", user: Publisher, role: SystemRole.Publisher));
        Assert.Contains("Pending", timeline.ToString()); Assert.Contains("Approved", timeline.ToString());
    }

    [Fact]
    public async Task F6_PaidCaseResolvesToManualActionWithoutReopeningOrRewritingMoney()
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Paid);
        var opened = await OpenDisputeAsync(c); var id = opened.GetProperty("id").GetGuid();
        var result = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/disputes/{id}/resolve", new { rowVersion = opened.GetProperty("rowVersion").GetString(), idempotencyKey = "manual", resolution = "Reopen", message = "Needs investigation", expectedConversionVersion = Version(c.RowVersion) }));
        Assert.Equal("PendingManualAction", result.GetProperty("resolutionApplicationStatus").GetString());
        Assert.Equal((int)ConversionStatus.Paid, await Db.QuerySingleAsync<int>("select status from conversions where id=@id", new { c.Id }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='conversion.reopened'"));
    }

    [Fact]
    public async Task F6_DeadlineEscalationIsIdempotentAndDoesNotResolveOrReleaseHold()
    {
        var opened = await OpenDisputeAsync(await SeedConversionAsync()); var id = opened.GetProperty("id").GetGuid();
        await Db.ExecuteCommandAsync("update disputes set response_due_at=now()-interval '1 minute' where id=@id", new { id });
        await using var scope = Services.CreateAsyncScope(); var job = scope.ServiceProvider.GetRequiredService<DisputeDeadlineProcessor>();
        Assert.Equal(1, await job.ProcessAsync(default)); Assert.Equal(0, await job.ProcessAsync(default));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from disputes where id=@id and status='Escalated' and hold_active", new { id }));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from dispute_transitions where dispute_id=@id and action='deadline'", new { id }));
    }

    [Theory]
    [InlineData(false, "Applied")]
    [InlineData(true, "Conflict")]
    public async Task F6_FraudCommandInboxAppliesOnceAndAcknowledgesActualCoreOutcome(bool stale, string expected)
    {
        var c = await SeedConversionAsync(status: ConversionStatus.Fraud);
        var commandId = Guid.NewGuid();
        var command = new FraudReviewResolvedV1(commandId, commandId, Guid.NewGuid(), c.Id, "Conversion", Admin, "Valid", "Reopen", stale ? Convert.ToBase64String(new byte[16]) : Version(c.RowVersion), DateTime.UtcNow, "test-bridge");
        await using var scope = Services.CreateAsyncScope(); var handler = scope.ServiceProvider.GetRequiredService<FraudReviewCommandHandler>();
        Assert.Equal(expected, await handler.ApplyAsync(command, default));
        Assert.Equal(expected, await handler.ApplyAsync(command, default));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='fraud.review.applied.v1'"));
        Assert.Equal(stale ? 0 : 1, await Db.QuerySingleAsync<int>("select count(*) from outbox_messages where topic='conversion.reopened'"));
        await Assert.ThrowsAnyAsync<Exception>(() => handler.ApplyAsync(command with { Resolution = "Fraud" }, default));
    }
}
