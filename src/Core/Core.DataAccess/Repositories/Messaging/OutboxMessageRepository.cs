using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Messaging;

public sealed class OutboxMessageRepository(IDbExecutor dbExecutor)
    : BaseRepository<OutboxMessageEntity, Guid>(dbExecutor), IOutboxMessageRepository
{
    // Lưu event cùng giao dịch hiện tại để relay có thể phát lại khi broker tạm lỗi.
    public async Task AddAsync(
        OutboxMessageEntity message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await InsertAsync(message, transaction, cancellationToken);
    }
}
