using System.Data;

namespace S2S.Infrastructure.Database;

public interface IUnitOfWork : IAsyncDisposable
{
    IDbConnection Connection { get; }

    IDbTransaction Transaction { get; }

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
