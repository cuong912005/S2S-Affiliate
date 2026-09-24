using System.Data;
using S2S.Core.Model.Conversions;

namespace S2S.Core.DataAccess.Repositories.Conversions;

public interface IConversionItemRepository : IBaseRepository<ConversionItemEntity, Guid>
{
    Task<IReadOnlyList<ConversionItemEntity>> GetByConversionIdsAsync(
        IReadOnlyList<Guid> conversionIds,
        CancellationToken cancellationToken = default);

    Task InsertManyAsync(
        IReadOnlyList<ConversionItemEntity> items,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default);
}
