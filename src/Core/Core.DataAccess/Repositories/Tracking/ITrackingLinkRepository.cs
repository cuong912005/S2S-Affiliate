using System.Data;
using S2S.Core.Model.Tracking;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Tracking;

// Tra mã link cần đọc trạng thái hiện hành vì link có thể bị tắt sau khi đã phát hành.
public interface ITrackingLinkRepository : IBaseRepository<TrackingLinkEntity, Guid>
{
    Task<TrackingLinkEntity?> GetByTrackingCodeAsync(string trackingCode, CancellationToken cancellationToken = default);

    Task<bool> TrackingCodeExistsAsync(string trackingCode, CancellationToken cancellationToken = default);

    Task<int> ChangeStatusAsync(Guid trackingLinkId, TrackingLinkStatus status, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
