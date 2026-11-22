using S2S.Core.Model.Dictionaries;

namespace S2S.Core.DataAccess.Repositories.Dictionaries;

// Tra mã kèm Advertiser để danh mục của các đối tác không bị trộn lẫn.
public interface IConversionTypeRepository : IBaseRepository<ConversionTypeEntity, Guid>
{
    Task<ConversionTypeEntity?> GetByAdvertiserAndCodeAsync(Guid advertiserId, string code, CancellationToken cancellationToken = default);
}
