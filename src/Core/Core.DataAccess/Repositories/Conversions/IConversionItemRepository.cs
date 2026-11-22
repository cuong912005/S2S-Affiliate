using System.Data;
using S2S.Core.Model.Conversions;

namespace S2S.Core.DataAccess.Repositories.Conversions;

// Bắt buộc giao dịch khi ghi nhiều dòng vì chi tiết phải nhất quán với đơn cha.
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
