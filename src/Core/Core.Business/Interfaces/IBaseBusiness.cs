using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Interfaces;

// Các thao tác sửa và xóa mang phiên bản để phát hiện dữ liệu đã thay đổi sau lần đọc.
public interface IBaseBusiness<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto>
{
    Task<TViewDto?> GetAsync(TKey id, CancellationToken cancellationToken = default);

    Task<PagedResult<TViewDto>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default);

    Task<TKey> CreateAsync(TCreateDto dto, CancellationToken cancellationToken = default);

    Task UpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken = default);

    Task DeleteAsync(TKey id, string? rowVersion, CancellationToken cancellationToken = default);
}
