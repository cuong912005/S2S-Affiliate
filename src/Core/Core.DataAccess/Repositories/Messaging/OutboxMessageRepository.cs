using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Messaging;

public sealed class OutboxMessageRepository(IDbExecutor dbExecutor)
    : BaseRepository<OutboxMessageEntity, Guid>(dbExecutor), IOutboxMessageRepository
{
    // Thêm sự kiện vào bảng Outbox trong trasaction hiện tại để CDC đọc và gửi event đến broker.
    public async Task AddAsync(
        OutboxMessageEntity message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await InsertAsync(message, transaction, cancellationToken);
    }
}
