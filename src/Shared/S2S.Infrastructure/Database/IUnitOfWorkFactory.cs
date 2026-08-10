using System.Data;

namespace S2S.Infrastructure.Database;

public interface IUnitOfWorkFactory
{
    Task<IUnitOfWork> BeginAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);
}
