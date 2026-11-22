using System.Data;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories;

// Giao dịch do nghiệp vụ truyền vào để nhiều repository có thể commit hoặc rollback cùng nhau.
public interface IBaseRepository<TEntity, TKey>
    where TEntity : BaseEntity<TKey>
{
    Task<TEntity?> GetByIdAsync(TKey id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TEntity>> GetListAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<PagedResult<TEntity>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<TKey> InsertAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> UpdateAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> SoftDeleteAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string fieldName, object value, CancellationToken cancellationToken = default);
}
