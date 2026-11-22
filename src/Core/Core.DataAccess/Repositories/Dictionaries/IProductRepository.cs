using S2S.Core.Model.Dictionaries;

namespace S2S.Core.DataAccess.Repositories.Dictionaries;

// SKU phải đi cùng Advertiser vì các đối tác có thể dùng trùng mã sản phẩm.
public interface IProductRepository : IBaseRepository<ProductEntity, Guid>
{
    Task<ProductEntity?> GetByAdvertiserAndSkuAsync(Guid advertiserId, string sku, CancellationToken cancellationToken = default);
}
