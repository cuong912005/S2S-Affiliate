using S2S.Core.Model.Dictionaries;

namespace S2S.Core.DataAccess.Repositories;

public interface IProductRepository : IBaseRepository<ProductEntity, Guid>
{
    Task<ProductEntity?> GetByAdvertiserAndSkuAsync(Guid advertiserId, string sku, CancellationToken cancellationToken = default);
}
