using S2S.Core.Model.Messaging;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Messaging;

// Thêm sự kiện vào bảng Outbox trong trasaction hiện tại để CDC đọc và gửi event đến broker.
public interface IOutboxMessageRepository
{
    Task AddAsync(
        OutboxMessageEntity message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
