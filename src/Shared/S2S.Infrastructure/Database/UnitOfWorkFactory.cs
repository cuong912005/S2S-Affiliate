using System.Data;

namespace S2S.Infrastructure.Database;

public sealed class UnitOfWorkFactory(IDbConnectionFactory connectionFactory) : IUnitOfWorkFactory
{
    // Khởi tạo kết nối và giao dịch cùng nhau để caller quản lý một vòng đời nhất quán.
    public Task<IUnitOfWork> BeginAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        return UnitOfWork.BeginAsync(connectionFactory, isolationLevel, cancellationToken);
    }
}
