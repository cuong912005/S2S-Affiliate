using S2S.Contracts.Events;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.Business.Reconciliations;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Reconciliations;
using S2S.Core.DataAccess.Repositories.Reporting;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using S2S.Infrastructure.ObjectStorage;
using System.Text.Json;
using S2S.Infrastructure.Exports;

namespace S2S.Core.Business.Services;

public sealed class ReconciliationBusiness(
    IReconciliationRepository reconciliationRepository,
    IReconciliationItemRepository reconciliationItemRepository,
    IReconciliationImportRowRepository reconciliationImportRowRepository,
    IReconciliationProfileRepository reconciliationProfileRepository,
    ICampaignRepository campaignRepository,
    IAuditLogRepository auditLogRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext,
    IAsyncTaskRepository asyncTaskRepository,
    IOutboxMessageRepository outboxMessageRepository,
    IObjectStorage objectStorage) : IReconciliationBusiness
{
    // Lấy chi tiết phiên đối soát.
    public async Task<ReconciliationView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken);
        if (entity is not null && userContext.Role == nameof(SystemRole.Advertiser) && entity.AdvertiserId != userContext.UserId) return null;
        return entity is null ? null : ToView(entity);
    }

    // Lấy dữ liệu phân trang phiên đối soát theo vai trò.
    public async Task<PagedResult<ReconciliationView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = userContext.Role == nameof(SystemRole.Advertiser) && userContext.UserId.HasValue
            ? await reconciliationRepository.GetPagedForAdvertiserAsync(userContext.UserId.Value, filter, cancellationToken)
            : await reconciliationRepository.GetPagedAsync(filter, cancellationToken);
        return new PagedResult<ReconciliationView>(
            result.Items.Select(ToView).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    // Chốt cấu hình nhập theo phiên để đổi profile sau đó không làm thay đổi cách đọc tệp cũ.
    public async Task<(Guid Id, string UploadUrl)> PrepareUploadAsync(PrepareReconciliationUploadRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ToDate < request.FromDate) throw new DomainException("invalid_reconciliation_date", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        if (request.FileSize <= 0 || request.FileSize > 100 * 1024 * 1024) throw new DomainException("invalid_file_size", "Kich thuoc file khong hop le.");
        if (!request.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw new DomainException("invalid_file_type", "Chi chap nhan file .xlsx.");
        var campaign = await campaignRepository.GetByIdAsync(request.CampaignId, cancellationToken) ?? throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
        if (userContext.Role == nameof(SystemRole.Advertiser) && campaign.AdvertiserId != userContext.UserId) throw DomainException.NotFound("campaign_not_found", "Khong tim thay chien dich.");
        ReconciliationImportProfile importProfile = new();
        if (request.ProfileId.HasValue)
        {
            var profile = await reconciliationProfileRepository.GetActiveForAdvertiserAsync(request.ProfileId.Value, campaign.AdvertiserId, cancellationToken)
                ?? throw DomainException.NotFound("profile_not_found", "Khong tim thay mau import.");
            importProfile = new(
                DeserializeMap(profile.MappingJson), DeserializeMap(profile.StatusMappingJson), profile.Timezone,
                profile.Culture, profile.AmountTolerance, profile.HeaderRow, profile.SheetName);
        }
        var id = Guid.NewGuid(); var key = $"reconciliations/{campaign.AdvertiserId:N}/{id:N}/input.xlsx";
        var entity = new ReconciliationEntity { Id = id, CampaignId = request.CampaignId, AdvertiserId = campaign.AdvertiserId, ProfileId = request.ProfileId, ProfileSnapshotJson = JsonSerializer.Serialize(importProfile), FromDate = request.FromDate, ToDate = request.ToDate, FileName = request.FileName.Trim(), ObjectStorageKey = key, InputObjectKey = key, InputFileSize = request.FileSize, Stage = ReconciliationStage.UploadPending, Status = AsyncTaskStatus.Pending, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId };
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await reconciliationRepository.InsertAsync(entity, uow.Transaction, cancellationToken);
        await WriteAuditAsync("prepare-reconciliation-upload", id, null, new { entity.CampaignId, entity.FromDate, entity.ToDate, entity.FileName }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return (id, $"/api/v1/reconciliations/{id}/file");
    }

    // Kiểm tra thông tin tệp trong kho lưu trữ trước khi xác nhận tải lên hoàn tất.
    public async Task CompleteUploadAsync(Guid id, UploadCompleteRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(entity);
        if (entity.Stage != ReconciliationStage.UploadPending) throw new DomainException("invalid_stage", "Phien khong san sang xac nhan upload.");
        var metadata = await objectStorage.HeadAsync(entity.ObjectStorageKey, cancellationToken) ?? throw new DomainException("upload_missing", "Chua tim thay file da tai len.");
        if (entity.InputFileSize.HasValue && metadata.Size != entity.InputFileSize.Value) throw new DomainException("upload_size_mismatch", "Kich thuoc file khong khop.");
        if (!string.IsNullOrWhiteSpace(request.Sha256) && !string.Equals(request.Sha256, metadata.ETag, StringComparison.OrdinalIgnoreCase)) throw new DomainException("upload_checksum_mismatch", "Checksum cua file khong khop.");
        entity.Stage = ReconciliationStage.Uploaded; entity.Status = AsyncTaskStatus.Pending; entity.InputFileHash = metadata.ETag;
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await reconciliationRepository.UpdateAsync(entity, uow.Transaction, cancellationToken);
        await WriteAuditAsync("complete-reconciliation-upload", id, null, new { metadata.Size, Hash = metadata.ETag }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // Kiểm tra quyền và trạng thái rồi chuyển nội dung tệp vào kho riêng.
    public async Task UploadFileAsync(Guid id, Stream content, string? contentType, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(entity);
        if (entity.Stage != ReconciliationStage.UploadPending) throw new DomainException("invalid_stage", "Phien khong san sang upload.");
        if (contentType is not null && !contentType.Equals("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", StringComparison.OrdinalIgnoreCase) && !contentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)) throw new DomainException("invalid_content_type", "Content type cua file khong hop le.");
        await objectStorage.UploadAsync(entity.ObjectStorageKey, content, contentType, cancellationToken);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await WriteAuditAsync("upload-reconciliation-file", id, null, new { entity.FileName }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // Lên lịch đọc bất đồng bộ để tệp lớn không giữ request HTTP trong suốt quá trình xử lý.
    public async Task<ReconciliationJobResponse> ReadAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat."); EnsureAccess(entity);
        if (entity.Stage != ReconciliationStage.Uploaded) throw new DomainException("invalid_stage", "Chi co the doc file da upload.");
        var task = new S2S.Core.Model.Tasks.AsyncTaskEntity { Id = Guid.NewGuid(), TaskType = "ReconciliationRead", AggregateId = id, OwnerId = userContext.UserId, PayloadJson = JsonSerializer.Serialize(new { id, entity.CampaignId, entity.ObjectStorageKey }), Status = AsyncTaskStatus.Pending, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId };
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await asyncTaskRepository.InsertAsync(task, uow.Transaction, cancellationToken); var changed = await reconciliationRepository.ChangeStageAsync(id, ReconciliationStage.Uploaded, ReconciliationStage.ReadQueued, AsyncTaskStatus.Pending, task.Id, uow.Transaction, cancellationToken); if (changed != 1) throw new DomainException("invalid_stage", "Phien dang duoc xu ly.");
        await outboxMessageRepository.AddAsync(new S2S.Core.Model.Messaging.OutboxMessageEntity { Id = Guid.NewGuid(), Topic = KafkaTopics.ReconciliationReadRequested, MessageKey = id.ToString(), PayloadJson = JsonSerializer.Serialize(new ReconciliationReadRequestedEvent(id, task.Id, entity.CampaignId, entity.ObjectStorageKey)), OccurredAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId }, uow.Transaction, cancellationToken);
        await WriteAuditAsync("read-reconciliation-file", id, null, new { task.Id }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken); return new(id, task.Id, task.Status, ReconciliationStage.ReadQueued, $"/api/v1/reconciliations/{id}/status");
    }

    // Lấy trạng thái và tiến độ hiện tại của phiên đối soát.
    public async Task<ReconciliationStatusView?> GetStatusAsync(Guid id, CancellationToken cancellationToken = default)
    { var e = await reconciliationRepository.GetByIdAsync(id, cancellationToken); if (e is not null) EnsureAccess(e); return e is null ? null : new(e.Id, e.Status, e.Stage, e.ProgressPercent, e.TotalRows, e.ValidRows, e.InvalidRows, e.MatchedRows, e.MismatchedRows, e.Stage == ReconciliationStage.Completed && !string.IsNullOrWhiteSpace(e.ResultObjectKey), e.ErrorCode, e.ErrorMessage); }

    // Chỉ so sánh sau khi đọc xong để kết quả không dựa trên tệp mới nhập một phần.
    public async Task<ReconciliationJobResponse> CompareAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var e = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat."); EnsureAccess(e); if (e.Stage != ReconciliationStage.Validated) throw new DomainException("invalid_stage", "File chua duoc validate.");
        var task = new S2S.Core.Model.Tasks.AsyncTaskEntity { Id = Guid.NewGuid(), TaskType = "ReconciliationCompare", AggregateId = id, OwnerId = userContext.UserId, PayloadJson = JsonSerializer.Serialize(new { id, e.CampaignId }), Status = AsyncTaskStatus.Pending, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId };
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken); await asyncTaskRepository.InsertAsync(task, uow.Transaction, cancellationToken); var changed = await reconciliationRepository.ChangeStageAsync(id, ReconciliationStage.Validated, ReconciliationStage.CompareQueued, AsyncTaskStatus.Pending, task.Id, uow.Transaction, cancellationToken); if (changed != 1) throw new DomainException("invalid_stage", "Phien dang duoc xu ly."); await outboxMessageRepository.AddAsync(new S2S.Core.Model.Messaging.OutboxMessageEntity { Id = Guid.NewGuid(), Topic = KafkaTopics.ReconciliationCompareRequested, MessageKey = id.ToString(), PayloadJson = JsonSerializer.Serialize(new ReconciliationCompareRequestedEvent(id, task.Id, e.CampaignId)), OccurredAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId }, uow.Transaction, cancellationToken); await WriteAuditAsync("compare-reconciliation", id, null, new { task.Id }, uow.Transaction, cancellationToken); await uow.CommitAsync(cancellationToken); return new(id, task.Id, task.Status, ReconciliationStage.CompareQueued, $"/api/v1/reconciliations/{id}/status");
    }

    public Task<(Stream Content, string FileName, string ContentType)> OpenResultAsync(Guid id, CancellationToken cancellationToken = default)
        => OpenResultAsync(id, "csv", cancellationToken);

    // Kiểm tra quyền, định dạng và trạng thái trước khi mở tệp kết quả.
    public async Task<(Stream Content, string FileName, string ContentType)> OpenResultAsync(Guid id, string format, CancellationToken cancellationToken = default)
    {
        var e = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(e);
        if (e.Stage != ReconciliationStage.Completed || string.IsNullOrWhiteSpace(e.ResultObjectKey)) throw new DomainException("result_not_ready", "Ket qua chua san sang.");
        format = TabularExport.NormalizeFormat(format);
        var key = Path.ChangeExtension(e.ResultObjectKey, format);
        if (await objectStorage.HeadAsync(key, cancellationToken) is null)
            throw new DomainException("result_file_unavailable", "Tep ket qua chua co trong kho luu tru. Hay tao phien doi soat moi.", 410);
        var stream = await objectStorage.OpenReadAsync(key, cancellationToken);
        try
        {
            var fileName = $"reconciliation-{id:N}.{format}";
            await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
            await WriteAuditAsync("download-reconciliation-result", id, null, new { File = fileName }, uow.Transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return (stream, fileName, TabularExport.ContentType(format));
        }
        catch { await stream.DisposeAsync(); throw; }
    }

    // Trả số liệu tổng hợp và thời điểm chụp dữ liệu đối soát.
    public async Task<ReconciliationResultView> GetResultAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var e = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(e);
        var outcomes = await reconciliationItemRepository.GetOutcomeCountsAsync(id, cancellationToken);
        return new(e.Id, e.Stage, e.TotalRows, e.ValidRows, e.InvalidRows, e.MatchedRows, e.MismatchedRows, e.OnlyInSystemRows, e.OnlyInAdvertiserRows, outcomes, e.SystemSnapshotAt, e.CompletedAt, e.Stage == ReconciliationStage.Completed && !string.IsNullOrWhiteSpace(e.ResultObjectKey));
    }

    // Lấy dữ liệu xem trước từ các dòng đầu vào đã xử lý.
    public async Task<PagedResult<ReconciliationImportRowView>> GetPreviewAsync(Guid id, QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var owner = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(owner);
        var result = await reconciliationImportRowRepository.GetPagedAsync(id, filter, cancellationToken);
        return new(result.Items.Select(x => new ReconciliationImportRowView(x.Id, x.RowNumber, x.NormalizedOrderId, x.NormalizedStatus, x.NormalizedAmount, x.NormalizedCurrency, x.NormalizedConvertedAt, x.ValidationStatus, DeserializeErrors(x.ErrorCodes))).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Lấy dữ liệu phân trang các dòng kết quả đối soát.
    public async Task<PagedResult<ReconciliationItemDetailView>> GetItemsAsync(Guid id, QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var owner = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(owner);
        var result = await reconciliationItemRepository.GetPagedAsync(id, filter, cancellationToken);
        return new(result.Items.Select(ToDetailView).ToArray(), result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Tạo lượt xử lý lại theo giai đoạn lỗi để không dùng nhầm trạng thái của lượt trước.
    public async Task<ReconciliationJobResponse> RetryAsync(Guid id, RetryReconciliationRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(entity);
        if (entity.Stage != ReconciliationStage.Failed) throw new DomainException("invalid_stage", "Chi co the retry phien that bai.");
        var previous = entity.CurrentTaskId.HasValue ? await asyncTaskRepository.GetByIdAsync(entity.CurrentTaskId.Value, cancellationToken) : null;
        var export = string.Equals(entity.ErrorCode, "export_failed", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(request.Phase) || string.Equals(request.Phase, "export", StringComparison.OrdinalIgnoreCase));
        var compare = !export && (string.Equals(request.Phase, "compare", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(request.Phase) && (string.Equals(entity.ErrorCode, "compare_failed", StringComparison.OrdinalIgnoreCase)
                || previous?.TaskType == "ReconciliationCompare")));
        var task = NewTask(export ? "ReconciliationExport" : compare ? "ReconciliationCompare" : "ReconciliationRead", id);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        await asyncTaskRepository.InsertAsync(task, uow.Transaction, cancellationToken);
        var queued = export ? ReconciliationStage.ExportQueued : compare ? ReconciliationStage.CompareQueued : ReconciliationStage.ReadQueued;
        if (await reconciliationRepository.QueueRetryAsync(id, ReconciliationStage.Failed, queued, task.Id, uow.Transaction, cancellationToken) != 1) throw new DomainException("invalid_stage", "Phien dang duoc xu ly.");
        IntegrationEvent message = export ? new ReconciliationExportRequestedEvent(id, task.Id) : compare
            ? new ReconciliationCompareRequestedEvent(id, task.Id, entity.CampaignId)
            : new ReconciliationReadRequestedEvent(id, task.Id, entity.CampaignId, entity.ObjectStorageKey);
        await AddOutboxAsync(export ? KafkaTopics.ReconciliationExportRequested : compare ? KafkaTopics.ReconciliationCompareRequested : KafkaTopics.ReconciliationReadRequested, id, message, uow.Transaction, cancellationToken);
        await WriteAuditAsync("retry-reconciliation", id, null, new { Phase = export ? "export" : compare ? "compare" : "read", task.Id }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new(id, task.Id, AsyncTaskStatus.Pending, queued, $"/api/v1/reconciliations/{id}/status");
    }

    // Hủy phiên đối soát nếu trạng thái hiện tại cho phép.
    public async Task CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken) ?? throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
        EnsureAccess(entity);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        if (await reconciliationRepository.CancelAsync(id, uow.Transaction, cancellationToken) != 1) throw new DomainException("invalid_stage", "Khong the huy phien dang xu ly hoac da hoan tat.");
        if (entity.CurrentTaskId.HasValue) await asyncTaskRepository.ChangeStatusAsync(entity.CurrentTaskId.Value, AsyncTaskStatus.Cancelled, null, null, uow.Transaction, cancellationToken);
        await WriteAuditAsync("cancel-reconciliation", id, null, new { Stage = ReconciliationStage.Cancelled }, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    private void EnsureAccess(ReconciliationEntity entity)
    {
        if (userContext.Role == nameof(SystemRole.Advertiser) && entity.AdvertiserId != userContext.UserId) throw DomainException.NotFound("reconciliation_not_found", "Khong tim thay doi soat.");
    }

    // Lấy danh sách kết quả theo phiên đối soát.
    public async Task<IReadOnlyList<ReconciliationItemView>> GetItemsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var owner = await reconciliationRepository.GetByIdAsync(id, cancellationToken); if (owner is null) return [];
        EnsureAccess(owner);
        var items = await reconciliationItemRepository.GetByReconciliationIdAsync(id, cancellationToken);
        return items.Select(item => new ReconciliationItemView(
            item.Id,
            item.OrderId,
            item.MatchStatus,
            item.Reason,
            item.SystemAmount,
            item.UploadedAmount)).ToArray();
    }

    private Task WriteAuditAsync(
        string action,
        Guid reconciliationId,
        object? before,
        object? after,
        System.Data.IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var audit = new S2S.Core.Model.Audit.AuditLogEntity
        {
            Id = Guid.NewGuid(),
            ActorId = userContext.UserId,
            ActorRole = userContext.Role,
            Action = action,
            ObjectType = nameof(ReconciliationEntity),
            ObjectId = reconciliationId.ToString(),
            BeforeJson = before is null ? null : System.Text.Json.JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : System.Text.Json.JsonSerializer.Serialize(after),
            IpAddress = userContext.IpAddress,
            UserAgent = userContext.UserAgent,
            CorrelationId = userContext.CorrelationId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        return auditLogRepository.InsertAsync(audit, transaction, cancellationToken);
    }

    private S2S.Core.Model.Tasks.AsyncTaskEntity NewTask(string taskType, Guid reconciliationId) => new()
    {
        Id = Guid.NewGuid(), TaskType = taskType, AggregateId = reconciliationId, OwnerId = userContext.UserId,
        PayloadJson = JsonSerializer.Serialize(new { reconciliationId }), Status = AsyncTaskStatus.Pending,
        CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId
    };

    private Task AddOutboxAsync(string topic, Guid reconciliationId, IntegrationEvent message, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
        => outboxMessageRepository.AddAsync(new S2S.Core.Model.Messaging.OutboxMessageEntity
        {
            Id = Guid.NewGuid(), Topic = topic, MessageKey = reconciliationId.ToString(),
            PayloadJson = JsonSerializer.Serialize(message, message.GetType()), OccurredAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, CreatedBy = userContext.UserId
        }, transaction, cancellationToken);

    private static Dictionary<string, string>? DeserializeMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(json); }
        catch (JsonException) { throw new DomainException("invalid_profile", "Mapping cua mau import khong hop le."); }
    }

    private static IReadOnlyList<string> DeserializeErrors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<string[]>(json) ?? []; } catch (JsonException) { return [json]; }
    }

    private static ReconciliationItemDetailView ToDetailView(ReconciliationItemEntity item) => new(
        item.Id, item.OrderId, item.Outcome, item.ReasonCodes, item.ConversionId, item.SourceRowNumber,
        item.SystemStatus, item.UploadedStatus, item.SystemAmount, item.UploadedAmount,
        item.SystemCurrency, item.UploadedCurrency, item.SystemConvertedAt, item.UploadedConvertedAt, item.AmountDifference,
        item.SystemRowVersion is null ? null : S2S.Core.Business.Concurrency.ConcurrencyGuard.Encode(item.SystemRowVersion));

    private static ReconciliationView ToView(ReconciliationEntity entity)
    {
        return new ReconciliationView(
            entity.Id,
            entity.CampaignId,
            entity.FromDate,
            entity.ToDate,
            entity.Status,
            entity.Stage,
            entity.TotalRows,
            entity.MatchedRows,
            entity.MismatchedRows,
            entity.CreatedAt);
    }
}
