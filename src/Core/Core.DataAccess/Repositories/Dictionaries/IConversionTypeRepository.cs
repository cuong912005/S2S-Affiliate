using S2S.Core.Model.Dictionaries;

namespace S2S.Core.DataAccess.Repositories.Dictionaries;

public interface IConversionTypeRepository : IBaseRepository<ConversionTypeEntity, Guid>
{
    Task<ConversionTypeEntity?> GetByAdvertiserAndCodeAsync(Guid advertiserId, string code, CancellationToken cancellationToken = default);
}
