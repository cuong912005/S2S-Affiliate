using System.Data;

namespace S2S.Infrastructure.Database;

public sealed class UnitOfWorkFactory(IDbConnectionFactory connectionFactory) : IUnitOfWorkFactory
{
    public Task<IUnitOfWork> BeginAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        return UnitOfWork.BeginAsync(connectionFactory, isolationLevel, cancellationToken);
    }
}
