using S2S.Core.Model.Tasks;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories;

public interface IAsyncTaskRepository : IBaseRepository<AsyncTaskEntity, Guid>
{
    Task<int> ChangeStatusAsync(
        Guid taskId,
        AsyncTaskStatus status,
        string? resultUrl,
        string? errorMessage,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
