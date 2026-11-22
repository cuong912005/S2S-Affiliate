using System.Data;

namespace S2S.Infrastructure.Database;

// Cho nghiệp vụ chọn isolation level theo yêu cầu nhất quán của từng giao dịch.
public interface IUnitOfWorkFactory
{
    Task<IUnitOfWork> BeginAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);
}
