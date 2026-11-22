using System.Data;
using S2S.Core.Model.Tracking;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Tracking;

public sealed class TrackingLinkRepository : BaseRepository<TrackingLinkEntity, Guid>, ITrackingLinkRepository
{
    private readonly IDbExecutor _dbExecutor;

    public TrackingLinkRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Đọc trạng thái hiện tại từ DB để lệnh tắt link có hiệu lực với click tiếp theo.
    public Task<TrackingLinkEntity?> GetByTrackingCodeAsync(string trackingCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from tracking_links
            where tracking_code = @trackingCode
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<TrackingLinkEntity>(sql, new { trackingCode }, cancellationToken: cancellationToken);
    }

    public async Task<bool> TrackingCodeExistsAsync(string trackingCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select count(1)
            from tracking_links
            where tracking_code = @trackingCode
              and is_deleted = false
            """;

        var count = await _dbExecutor.QuerySingleAsync<long>(sql, new { trackingCode }, cancellationToken: cancellationToken);
        return count > 0;
    }

    public Task<int> ChangeStatusAsync(Guid trackingLinkId, TrackingLinkStatus status, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update tracking_links
            set status = @status,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @trackingLinkId
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { trackingLinkId, status, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }
}
