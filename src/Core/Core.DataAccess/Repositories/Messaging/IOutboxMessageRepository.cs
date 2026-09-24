using S2S.Core.Model.Messaging;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Messaging;

public interface IOutboxMessageRepository
{
    Task AddAsync(
        OutboxMessageEntity message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
