using System.Data;
using S2S.Core.Model.Reconciliations;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public sealed record ReconciliationArtifact(Guid ReconciliationId, string? InputObjectKey, string? ResultObjectKey);
public sealed record StuckReconciliation(Guid ReconciliationId, Guid TaskId);

// Chuyển giai đoạn kèm task hiện tại để worker cũ không điều khiển lượt chạy mới.
public interface IReconciliationRepository : IBaseRepository<ReconciliationEntity, Guid>
{
    Task<int> ChangeStatusAsync(
        Guid reconciliationId,
        AsyncTaskStatus status,
        string? errorMessage = null,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
    Task<int> ChangeStageAsync(Guid reconciliationId, ReconciliationStage expected, ReconciliationStage next, AsyncTaskStatus status, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> StartPhaseAsync(Guid reconciliationId, Guid taskId, ReconciliationStage expected, ReconciliationStage next, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> UpdateProgressAsync(Guid reconciliationId, ReconciliationStage stage, int progressPercent, int totalRows, int validRows, int invalidRows, string? errorCode = null, string? errorMessage = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> CompleteReadAsync(Guid reconciliationId, Guid taskId, int totalRows, int validRows, int invalidRows, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> QueueExportAsync(Guid reconciliationId, Guid taskId, DateTime systemSnapshotAt, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> AcquireExportAsync(Guid reconciliationId, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> CompleteExportAsync(Guid reconciliationId, Guid taskId, string resultObjectKey, DateTime systemSnapshotAt, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> FailPhaseAsync(Guid reconciliationId, Guid taskId, string errorCode, string errorMessage, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> QueueRetryAsync(Guid reconciliationId, ReconciliationStage expectedStage, ReconciliationStage queuedStage, Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> CancelAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReconciliationArtifact>> GetExpiredArtifactsAsync(DateTime cutoff, int limit, CancellationToken cancellationToken = default);
    Task<int> ClearArtifactKeysAsync(Guid reconciliationId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StuckReconciliation>> GetStuckAsync(DateTime heartbeatCutoff, int limit, CancellationToken cancellationToken = default);
    Task<PagedResult<ReconciliationEntity>> GetPagedForAdvertiserAsync(Guid advertiserId, QueryFilter filter, CancellationToken cancellationToken = default);
}
