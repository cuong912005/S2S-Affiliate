using S2S.Core.Model.Dictionaries;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Dictionaries;

public sealed class ConversionTypeRepository : BaseRepository<ConversionTypeEntity, Guid>, IConversionTypeRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ConversionTypeRepository(IDbExecutor dbExecutor) : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Mã loại chuyển đổi chỉ duy nhất trong phạm vi Advertiser và được so không phân biệt hoa thường.
    public Task<ConversionTypeEntity?> GetByAdvertiserAndCodeAsync(
        Guid advertiserId,
        string code,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select * from vw_dictionary_conversion_types
            where advertiser_id = @advertiserId
              and lower(code) = lower(@code)
              and is_deleted = false
            """;
        return _dbExecutor.QuerySingleAsync<ConversionTypeEntity>(sql, new { advertiserId, code }, cancellationToken: cancellationToken);
    }
}
