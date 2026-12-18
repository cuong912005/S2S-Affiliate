using System.Data;
using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Conversions;

public sealed class ConversionItemRepository : BaseRepository<ConversionItemEntity, Guid>, IConversionItemRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ConversionItemRepository(IDbExecutor dbExecutor) : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Đọc các dòng hàng của các đơn chuyển đổi được yêu cầu.
    public Task<IReadOnlyList<ConversionItemEntity>> GetByConversionIdsAsync(
        IReadOnlyList<Guid> conversionIds,
        CancellationToken cancellationToken = default)
    {
        if (conversionIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<ConversionItemEntity>>([]);
        }

        const string sql = """
            select * from vw_core_conversion_items
            where conversion_id = any(@conversionIds)
              and is_deleted = false
            order by created_at, id
            """;
        return _dbExecutor.QueryAsync<ConversionItemEntity>(sql, new { conversionIds = conversionIds.ToArray() }, cancellationToken: cancellationToken);
    }

    // Các dòng hàng dùng giao dịch của đơn để không để lại đơn chỉ có một phần chi tiết.
    public async Task InsertManyAsync(
        IReadOnlyList<ConversionItemEntity> items,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        foreach (var item in items)
        {
            await InsertAsync(item, transaction, cancellationToken);
        }
    }
}
