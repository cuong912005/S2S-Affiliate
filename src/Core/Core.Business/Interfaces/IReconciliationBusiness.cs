using S2S.Contracts.Reconciliations;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

// Tách tải tệp, đọc và so sánh để công việc dài được theo dõi và retry theo từng giai đoạn.
public interface IReconciliationBusiness
{
    Task<ReconciliationView?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<ReconciliationView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<(Guid Id, string UploadUrl)> PrepareUploadAsync(PrepareReconciliationUploadRequest request, CancellationToken cancellationToken = default);
    Task CompleteUploadAsync(Guid id, UploadCompleteRequest request, CancellationToken cancellationToken = default);
    Task UploadFileAsync(Guid id, Stream content, string? contentType, CancellationToken cancellationToken = default);
    Task<ReconciliationJobResponse> ReadAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ReconciliationStatusView?> GetStatusAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ReconciliationJobResponse> CompareAsync(Guid id, CancellationToken cancellationToken = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenResultAsync(Guid id, CancellationToken cancellationToken = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenResultAsync(Guid id, string format, CancellationToken cancellationToken = default);
    Task<ReconciliationResultView> GetResultAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PagedResult<ReconciliationImportRowView>> GetPreviewAsync(Guid id, QueryFilter filter, CancellationToken cancellationToken = default);
    Task<PagedResult<ReconciliationItemDetailView>> GetItemsAsync(Guid id, QueryFilter filter, CancellationToken cancellationToken = default);
    Task<ReconciliationJobResponse> RetryAsync(Guid id, RetryReconciliationRequest request, CancellationToken cancellationToken = default);
    Task CancelAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReconciliationItemView>> GetItemsAsync(Guid id, CancellationToken cancellationToken = default);
}
