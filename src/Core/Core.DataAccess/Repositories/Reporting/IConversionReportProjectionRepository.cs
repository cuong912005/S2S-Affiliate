using System.Data;
using S2S.Contracts.Events;

namespace S2S.Core.DataAccess.Repositories.Reporting;

// Projection và dấu đã xử lý dùng cùng giao dịch để số liệu hội tụ khi Kafka phát lại.
public interface IConversionReportProjectionRepository
{
    Task<bool> TryBeginEventAsync(ConversionChangedEvent message, IDbTransaction transaction, CancellationToken cancellationToken = default);

    Task EnqueueAsync(ConversionChangedEvent message, IDbTransaction transaction, CancellationToken cancellationToken = default);
}
