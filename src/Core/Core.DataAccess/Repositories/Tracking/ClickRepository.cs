using S2S.Core.Model.Tracking;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Tracking;

public sealed class ClickRepository : BaseRepository<ClickEntity, Guid>, IClickRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ClickRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Tra trực tiếp mã click đã ghi nhận để postback chỉ gắn với nguồn theo dõi có thật.
    public Task<ClickEntity?> GetByClickCodeAsync(string clickCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from clicks
            where click_code = @clickCode
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<ClickEntity>(sql, new { clickCode }, cancellationToken: cancellationToken);
    }

    public async Task<bool> ClickCodeExistsAsync(string clickCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select count(1)
            from clicks
            where click_code = @clickCode
              and is_deleted = false
            """;

        var count = await _dbExecutor.QuerySingleAsync<long>(sql, new { clickCode }, cancellationToken: cancellationToken);
        return count > 0;
    }
}
