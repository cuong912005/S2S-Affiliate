using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using S2S.Contracts.Events;
using S2S.Contracts.Reports;
using S2S.Core.Business.Contexts;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.Model.Messaging;
using S2S.Core.Model.Tasks;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.ObjectStorage;
using S2S.Infrastructure.Exports;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Reports;

public sealed record ReportExportDownload(Stream Content, string ContentType, string FileName);

public sealed class ReportCsvExportBusiness(ReportCsvExportRepository exports, IAsyncTaskRepository tasks,
    IOutboxMessageRepository outbox, IUnitOfWorkFactory transactions, IUserContext actor, IObjectStorage storage)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // Kiểm tra bộ lọc và quyền xuất rồi tạo tác vụ cùng sự kiện.
    public async Task<ExportTaskView> CreateAsync(ExportReportRequest request, CancellationToken ct)
    {
        var scoped = ReportExportPolicy.ValidateAndScope(request, actor);
        var asOf = DateTime.UtcNow;
        var task = new AsyncTaskEntity { Id = Guid.NewGuid(), TaskType = "report-export:" + scoped.ReportType,
            Status = AsyncTaskStatus.Pending, PayloadJson = JsonSerializer.Serialize(scoped, Json),
            CreatedAt = asOf, CreatedBy = actor.UserId, OwnerId = actor.UserId };
        await using var tx = await transactions.BeginAsync(cancellationToken: ct);
        await tasks.InsertAsync(task, tx.Transaction, ct);
        await exports.AddMetadataAsync(task.Id, actor.Role, asOf, tx.Transaction, ct);
        var message = new ReportExportRequestedEvent(task.Id, scoped.ReportType, scoped.Format, scoped.Range.FromDate, scoped.Range.ToDate)
            { CorrelationId = actor.CorrelationId };
        await outbox.AddAsync(new OutboxMessageEntity { Id = message.EventId, Topic = KafkaTopics.ReportExportRequested,
            MessageKey = task.Id.ToString(), PayloadJson = JsonSerializer.Serialize(message, Json), OccurredAt = message.OccurredAt,
            CreatedAt = asOf, CreatedBy = actor.UserId }, tx.Transaction, ct);
        await tx.CommitAsync(ct);
        return new ExportTaskView(task.Id, scoped.ReportType, task.Status, null, null, AsOf: asOf, Format: scoped.Format);
    }

    private async Task<ReportExportJob?> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var job = await exports.GetAsync(id, ct);
        if (job is null) return null;
        if (job.CreatedBy != actor.UserId || !job.TaskType.StartsWith("report-export:", StringComparison.Ordinal))
            throw DomainException.NotFound("export_task_not_found", "Khong tim thay tac vu.");
        ReportExportPolicy.Authorize(job.TaskType[14..], actor);
        if (job.OwnerRole is not null && job.OwnerRole != actor.Role)
            throw new DomainException("report_export_role_changed", "Quyen bao cao da thay doi; hay tao yeu cau moi.", 403);
        return job;
    }

    // Lấy trạng thái tác vụ và thông tin tải tệp còn hiệu lực.
    public async Task<ExportTaskView?> GetAsync(Guid id, CancellationToken ct)
    {
        var job = await GetOwnedAsync(id, ct);
        if (job is null) return null;
        var canDownload = job.Status == 3 && job.ObjectKey is not null && job.ExpiresAt > DateTime.UtcNow;
        return new ExportTaskView(id, job.TaskType[14..], (AsyncTaskStatus)job.Status,
            canDownload ? $"/api/v1/reports/export-tasks/{id}/download" : null, job.ErrorMessage,
            job.ProgressPercent, job.Attempt, job.AsOf, job.ExpiresAt, job.SizeBytes, canDownload, JobFormat(job));
    }

    // Kiểm tra lại chủ sở hữu, trạng thái và hạn tệp tại thời điểm tải vì quyền truy cập có thể đã đổi.
    public async Task<ReportExportDownload> DownloadAsync(Guid id, CancellationToken ct)
    {
        var job = await GetOwnedAsync(id, ct) ?? throw DomainException.NotFound("export_task_not_found", "Khong tim thay tac vu.");
        if (job.Status != 3) throw DomainException.Conflict("export_not_completed", "Tep chua san sang.");
        if (job.ExpiresAt is null || job.ExpiresAt <= DateTime.UtcNow || job.ObjectKey is null)
            throw new DomainException("export_expired", "Tep da het han. Hay tao yeu cau xuat moi.", 410);
        if (await storage.HeadAsync(job.ObjectKey, ct) is null)
            throw new DomainException("export_file_unavailable", "Tep khong con trong kho luu tru. Hay tao yeu cau moi.", 410);
        var format = JobFormat(job);
        return new ReportExportDownload(await storage.OpenReadAsync(job.ObjectKey, ct), TabularExport.ContentType(format), $"report-{id:N}.{format}");
    }

    private static string JobFormat(ReportExportJob job) =>
        TabularExport.NormalizeFormat(JsonSerializer.Deserialize<ExportReportRequest>(job.PayloadJson ?? "{}", Json)?.Format ?? "csv");

    // Chạy lại tác vụ xuất bị lỗi sau khi kiểm tra quyền của người yêu cầu.
    public async Task<ExportTaskView> RetryAsync(Guid id, CancellationToken ct)
    {
        await GetOwnedAsync(id, ct);
        if (await exports.RetryAsync(id, actor.UserId!.Value, ct) == 0)
            throw DomainException.Conflict("export_retry_unavailable", "Chi thu lai tac vu that bai.");
        // RetryAsync lưu thao tác đặt lại và yêu cầu Kafka cho lần chạy mới trong cùng một giao dịch.
        return (await GetAsync(id, ct))!;
    }
}

public static class ReportCsvExportServiceCollectionExtensions
{
    public static IServiceCollection AddReportCsvExport(this IServiceCollection services)
    {
        services.AddScoped<ReportCsvExportRepository>();
        services.AddScoped<ReportExportDataRepository>();
        services.TryAddScoped<RevenueGridRepository>();
        services.AddScoped<ReportCsvExportBusiness>();
        services.AddScoped<ReportCsvExportProcessor>();
        return services;
    }
}
