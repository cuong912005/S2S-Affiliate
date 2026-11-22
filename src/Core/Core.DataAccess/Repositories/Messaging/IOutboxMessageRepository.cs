using S2S.Core.Model.Messaging;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Messaging;

// Bắt buộc giao dịch để sự kiện chỉ được phát cho dữ liệu nghiệp vụ đã commit.
public interface IOutboxMessageRepository
{
    Task AddAsync(
        OutboxMessageEntity message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
