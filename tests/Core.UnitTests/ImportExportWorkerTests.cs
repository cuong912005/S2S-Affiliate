using System.Reflection;
using System.Text;
using ClosedXML.Excel;
using Core.Export.Worker;
using Core.Import.Worker;
using Core.Reconciliation.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Pdf.IO;
using S2S.Contracts.Events;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Messaging;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.Infrastructure.ObjectStorage;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Results;

namespace Core.UnitTests;

public sealed class ImportExportWorkerTests
{
    private static readonly MessageContext Context = new("test", null, 0, 0, null);

    [Fact]
    public async Task ImportReadsUploadedWorkbookAndDuplicateDoesNotInsertAgain()
    {
        var state = new JobState();
        state.Reconciliation.Stage = ReconciliationStage.ReadQueued;
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Orders");
            var headers = new[] { "order_id", "status", "order_amount", "currency", "converted_at" };
            for (var col = 0; col < headers.Length; col++) sheet.Cell(1, col + 1).Value = headers[col];
            sheet.Cell(2, 1).Value = "import-001";
            sheet.Cell(2, 2).Value = "Approved";
            sheet.Cell(2, 3).Value = 123.45m;
            sheet.Cell(2, 4).Value = "VND";
            sheet.Cell(2, 5).Value = "2026-11-14T09:00:00Z";
            sheet.Row(2).CopyTo(sheet.Row(3)); // Các hàng XML dạng gọn nằm liên tiếp, có một đơn hàng bị trùng.
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            state.Storage.Files["input.xlsx"] = stream.ToArray();
        }
        var rows = new List<ReconciliationImportRowEntity>();
        Task InsertRows(object?[] args) { rows.AddRange((IReadOnlyList<ReconciliationImportRowEntity>)args[1]!); return Task.CompletedTask; }
        var rowRepo = Stub<IReconciliationImportRowRepository>((method, args) => method switch
        {
            "DeleteByReconciliationIdAsync" => Task.FromResult(0),
            "InsertBatchAsync" => InsertRows(args),
            _ => throw new NotSupportedException(method)
        });
        var handler = new ReconciliationReadHandler(state.Storage, new ReconciliationImportService(), state.Repository,
            rowRepo, state.Tasks, state.Outbox, state.Transactions, new ReconciliationMetrics(), NullLogger<ReconciliationReadHandler>.Instance);
        var delivery = new ReconciliationReadRequestedEvent(state.Reconciliation.Id, state.TaskId, state.Reconciliation.CampaignId, "input.xlsx");
        await handler.HandleAsync(delivery, Context);
        await handler.HandleAsync(delivery, Context);
        Assert.Equal(2, rows.Count);
        var row = rows[0];
        Assert.Equal("import-001", row.NormalizedOrderId);
        Assert.Equal(123.45m, row.NormalizedAmount);
        Assert.Equal("Valid", row.ValidationStatus);
        Assert.Equal("Invalid", rows[1].ValidationStatus);
        Assert.Contains("duplicate_order_id", rows[1].ErrorCodes);
        Assert.Equal(ReconciliationStage.Validated, state.Reconciliation.Stage);
        Assert.Equal(KafkaTopics.ReconciliationReadCompleted, Assert.Single(state.Events).Topic);
    }

    [Fact]
    public async Task CompareQueuesExportWithoutProducingFilesOrCompletingTask()
    {
        var state = new JobState();
        var compared = false;
        state.Reconciliation.Stage = ReconciliationStage.CompareQueued;
        var items = Stub<IReconciliationItemRepository>((method, _) => method switch
        {
            "ReplaceComparisonResultsAsync" => MarkCompared(),
            "GetOutcomeCountsAsync" => Task.FromResult<IReadOnlyDictionary<string, int>>(new Dictionary<string, int> { ["Matched"] = 1 }),
            _ => throw new NotSupportedException(method)
        });
        Task MarkCompared() { compared = true; return Task.CompletedTask; }
        var handler = new ReconciliationCompareHandler(state.Repository, items, state.Tasks, state.Outbox, state.Transactions,
            new ReconciliationMetrics(), NullLogger<ReconciliationCompareHandler>.Instance);
        var message = new ReconciliationCompareRequestedEvent(state.Reconciliation.Id, state.TaskId, state.Reconciliation.CampaignId);
        await handler.HandleAsync(message, Context);
        Assert.True(compared);
        Assert.Equal(ReconciliationStage.ExportQueued, state.Reconciliation.Stage);
        Assert.False(state.Completed);
        Assert.Equal(KafkaTopics.ReconciliationExportRequested, Assert.Single(state.Events).Topic);
        Assert.Empty(state.Storage.Files);
    }

    [Fact]
    public async Task ExportProducesNativeFilesBeforeCompletionAndDuplicateDoesNotRegenerate()
    {
        var state = new JobState();
        var message = new ReconciliationExportRequestedEvent(state.Reconciliation.Id, state.TaskId);
        var handler = state.Handler();
        await handler.HandleAsync(message, Context);
        Assert.True(state.Completed);
        Assert.Equal(ReconciliationStage.Completed, state.Reconciliation.Stage);
        Assert.Equal(3, state.Storage.Files.Count);
        var csv = state.Storage.Files.Single(x => x.Key.EndsWith(".csv")).Value;
        Assert.Contains("order-001", Encoding.UTF8.GetString(csv));
        using (var workbook = new XLWorkbook(new MemoryStream(state.Storage.Files.Single(x => x.Key.EndsWith(".xlsx")).Value)))
        {
            Assert.Equal("order-001", workbook.Worksheet("Dữ liệu").Cell(2, 1).GetString());
            Assert.Equal(123.45m, workbook.Worksheet("Dữ liệu").Cell(2, 6).GetValue<decimal>());
        }
        using (var pdf = PdfReader.Open(new MemoryStream(state.Storage.Files.Single(x => x.Key.EndsWith(".pdf")).Value), PdfDocumentOpenMode.Import))
            Assert.True(pdf.PageCount > 0);
        Assert.Single(state.Events, x => x.Topic == KafkaTopics.ReconciliationCompleted);
        await handler.HandleAsync(message, Context);
        Assert.Equal(3, state.Storage.UploadCount);
        Assert.Single(state.Events, x => x.Topic == KafkaTopics.ReconciliationCompleted);
    }

    [Fact]
    public async Task ExportStorageFailureFailsTaskAndDoesNotPublishCompletion()
    {
        var state = new JobState();
        state.Storage.FailUploads = true;
        await state.Handler().HandleAsync(new(state.Reconciliation.Id, state.TaskId), Context);
        Assert.False(state.Completed);
        Assert.Equal(ReconciliationStage.Failed, state.Reconciliation.Stage);
        Assert.Equal("export_failed", state.Reconciliation.ErrorCode);
        Assert.Contains(state.Events, x => x.Topic == KafkaTopics.ReconciliationFailed);
        Assert.Contains(state.Events, x => x.Topic == KafkaTopics.ReconciliationDeadLetter);
        Assert.DoesNotContain(state.Events, x => x.Topic == KafkaTopics.ReconciliationCompleted);
    }

    [Fact]
    public async Task StaleExportMessageCannotAcquireNewRetryTask()
    {
        var state = new JobState();
        await state.Handler().HandleAsync(new(state.Reconciliation.Id, Guid.NewGuid()), Context);
        Assert.Empty(state.Storage.Files);
        Assert.Empty(state.Events);
        Assert.Equal(ReconciliationStage.ExportQueued, state.Reconciliation.Stage);
    }

    private sealed class JobState
    {
        public Guid TaskId { get; } = Guid.NewGuid();
        public ReconciliationEntity Reconciliation { get; } = new()
        {
            Id = Guid.NewGuid(), CampaignId = Guid.NewGuid(), Stage = ReconciliationStage.ExportQueued,
            SystemSnapshotAt = DateTime.UtcNow, FromDate = new(2026, 11, 1), ToDate = new(2026, 11, 14)
        };
        public bool Completed { get; private set; }
        public List<OutboxMessageEntity> Events { get; } = [];
        public MemoryStorage Storage { get; } = new();
        public IReconciliationRepository Repository { get; }
        public IAsyncTaskRepository Tasks { get; }
        public IOutboxMessageRepository Outbox { get; }
        public IUnitOfWorkFactory Transactions { get; } = Stub<IUnitOfWorkFactory>((_, _) =>
            Task.FromResult(Stub<IUnitOfWork>((method, _) => method switch
            {
                "get_Transaction" => null,
                "CommitAsync" or "RollbackAsync" => Task.CompletedTask,
                "DisposeAsync" => ValueTask.CompletedTask,
                _ => throw new NotSupportedException(method)
            })));

        public JobState()
        {
            Repository = Stub<IReconciliationRepository>((method, args) => method switch
            {
                "GetByIdAsync" => Task.FromResult<ReconciliationEntity?>(Reconciliation),
                "AcquireExportAsync" => Task.FromResult(Acquire((Guid)args[1]!)),
                "StartPhaseAsync" => Task.FromResult((Guid)args[1]! == TaskId && Reconciliation.Stage == (ReconciliationStage)args[2]! ? SetStage((ReconciliationStage)args[3]!) : 0),
                "UpdateProgressAsync" => Task.FromResult(1),
                "CompleteReadAsync" => Task.FromResult(SetStage(ReconciliationStage.Validated)),
                "QueueExportAsync" => Task.FromResult(SetStage(ReconciliationStage.ExportQueued)),
                "CompleteExportAsync" => CompleteFiles(),
                "FailPhaseAsync" => Fail((string)args[2]!),
                _ => throw new NotSupportedException(method)
            });
            Tasks = Stub<IAsyncTaskRepository>((method, _) => method switch
            {
                "StartAsync" or "HeartbeatAsync" or "FailAsync" => Task.FromResult(1),
                "CompleteAsync" => Complete(),
                _ => throw new NotSupportedException(method)
            });
            Outbox = Stub<IOutboxMessageRepository>((method, args) =>
            {
                Assert.Equal("AddAsync", method);
                Events.Add((OutboxMessageEntity)args[0]!);
                return Task.CompletedTask;
            });
        }

        public ReconciliationExportHandler Handler()
        {
            var item = new ReconciliationItemEntity { OrderId = "order-001", Outcome = ReconciliationOutcome.Matched,
                SystemAmount = 123.45m, UploadedAmount = 123.45m, SystemCurrency = "VND", UploadedCurrency = "VND" };
            var items = Stub<IReconciliationItemRepository>((method, _) => method switch
            {
                "GetPagedAsync" => Task.FromResult(new PagedResult<ReconciliationItemEntity>([item], 1, 200, 1)),
                "GetOutcomeCountsAsync" => Task.FromResult<IReadOnlyDictionary<string, int>>(new Dictionary<string, int> { ["Matched"] = 1 }),
                _ => throw new NotSupportedException(method)
            });
            return new(Storage, Repository, items, Tasks, Outbox, Transactions, NullLogger<ReconciliationExportHandler>.Instance);
        }

        private int Acquire(Guid id) => id == TaskId && Reconciliation.Stage == ReconciliationStage.ExportQueued
            ? SetStage(ReconciliationStage.Exporting) : 0;
        private int SetStage(ReconciliationStage stage) { Reconciliation.Stage = stage; return 1; }
        private Task<int> CompleteFiles()
        {
            Assert.Equal(3, Storage.Files.Count);
            return Task.FromResult(SetStage(ReconciliationStage.Completed));
        }
        private Task<int> Complete() { Completed = true; return Task.FromResult(1); }
        private Task<int> Fail(string code) { Reconciliation.ErrorCode = code; return Task.FromResult(SetStage(ReconciliationStage.Failed)); }
    }

    public class InterfaceStub : DispatchProxy
    {
        public Func<string, object?[], object?> Call { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Call(method!.Name, args ?? []);
    }

    private static T Stub<T>(Func<string, object?[], object?> call) where T : class
    {
        var value = DispatchProxy.Create<T, InterfaceStub>();
        ((InterfaceStub)(object)value).Call = call;
        return value;
    }

    private sealed class MemoryStorage : IObjectStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public int UploadCount { get; private set; }
        public bool FailUploads { get; set; }
        public async Task UploadAsync(string key, Stream stream, string? contentType, CancellationToken ct = default)
        {
            if (FailUploads) throw new IOException("Test storage outage");
            using var output = new MemoryStream();
            await stream.CopyToAsync(output, ct);
            Files[key] = output.ToArray();
            UploadCount++;
        }
        public Task DeleteAsync(string key, CancellationToken ct = default) { Files.Remove(key); return Task.CompletedTask; }
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => Task.FromResult<Stream>(new MemoryStream(Files[key]));
        public Task<ObjectMetadata?> HeadAsync(string key, CancellationToken ct = default) => Task.FromResult<ObjectMetadata?>(Files.TryGetValue(key, out var bytes) ? new(bytes.Length, null, null) : null);
        public Task<string> CreateUploadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> CreateDownloadUrlAsync(string key, TimeSpan life, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
