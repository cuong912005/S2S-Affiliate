using System.Data;

namespace S2S.Infrastructure.Database;

// Caller quyết định commit; dispose phải giải phóng giao dịch chưa hoàn thành.
public interface IUnitOfWork : IAsyncDisposable
{
    IDbConnection Connection { get; }

    IDbTransaction Transaction { get; }

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
