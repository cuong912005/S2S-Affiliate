using S2S.Core.Model.Tasks;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Reporting;

// Heartbeat tách khỏi trạng thái hoàn tất để giám sát phân biệt job dài với worker đã dừng.
public interface IAsyncTaskRepository : IBaseRepository<AsyncTaskEntity, Guid>
{
    Task<int> ChangeStatusAsync(
        Guid taskId,
        AsyncTaskStatus status,
        string? resultUrl,
        string? errorMessage,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
    Task<int> StartAsync(Guid taskId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> HeartbeatAsync(Guid taskId, int progressPercent, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> CompleteAsync(Guid taskId, int progressPercent = 100, string? resultUrl = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    Task<int> FailAsync(Guid taskId, string errorMessage, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
