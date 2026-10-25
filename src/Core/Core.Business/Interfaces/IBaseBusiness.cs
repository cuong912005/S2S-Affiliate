using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

public interface IBaseBusiness<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto>
{
    Task<TViewDto?> GetAsync(TKey id, CancellationToken cancellationToken = default);

    Task<PagedResult<TViewDto>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<TKey> CreateAsync(TCreateDto dto, CancellationToken cancellationToken = default);

    Task UpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken = default);

    Task DeleteAsync(TKey id, string? rowVersion, CancellationToken cancellationToken = default);
}
