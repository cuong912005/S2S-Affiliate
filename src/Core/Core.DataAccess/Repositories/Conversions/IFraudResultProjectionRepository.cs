using System.Data;
using S2S.Contracts.Events;

namespace S2S.Core.DataAccess.Repositories.Conversions;

// Dấu đã xử lý và kết quả Fraud phải commit cùng nhau để retry không làm mất cập nhật.
public interface IFraudResultProjectionRepository
{
    Task<bool> TryBeginEventAsync(
        FraudEvaluatedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);

    Task<int> ProjectAsync(
        FraudEvaluatedEvent message,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
