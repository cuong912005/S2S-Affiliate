using S2S.Core.Model.Dictionaries;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Dictionaries;

public sealed class ProductRepository : BaseRepository<ProductEntity, Guid>, IProductRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ProductRepository(IDbExecutor dbExecutor) : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // So SKU trong phạm vi Advertiser để không gán nhầm sản phẩm của đối tác khác.
    public Task<ProductEntity?> GetByAdvertiserAndSkuAsync(
        Guid advertiserId,
        string sku,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select * from vw_dictionary_products
            where advertiser_id = @advertiserId
              and lower(sku) = lower(@sku)
              and is_deleted = false
            """;
        return _dbExecutor.QuerySingleAsync<ProductEntity>(sql, new { advertiserId, sku }, cancellationToken: cancellationToken);
    }
}
