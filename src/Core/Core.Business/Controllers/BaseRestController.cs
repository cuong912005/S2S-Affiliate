using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Core.Business.Interfaces;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Controllers;

[ApiController]
public abstract class BaseRestController<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto, TBusiness>(
    TBusiness business)
    : ControllerBase
    where TEntity : BaseEntity<TKey>
    where TBusiness : IBaseBusiness<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto>
{
    [HttpGet("{id}")]
    public virtual async Task<ActionResult<ApiResponse<TViewDto>>> GetByIdAsync(
        [FromRoute] TKey id,
        CancellationToken cancellationToken)
    {
        var result = await business.GetAsync(id, cancellationToken);

        if (result is null)
        {
            return NotFound(ApiResponse<TViewDto>.Fail("not_found", "Khong tim thay du lieu."));
        }

        return Ok(ApiResponse<TViewDto>.Ok(result));
    }

    [HttpPost("search")]
    public virtual async Task<ActionResult<ApiResponse<PagedResult<TViewDto>>>> SearchAsync(
        [FromBody] QueryFilter filter,
        CancellationToken cancellationToken)
    {
        var result = await business.GetPagedAsync(filter, cancellationToken);
        return Ok(ApiResponse<PagedResult<TViewDto>>.Ok(result));
    }

    [HttpPost]
    public virtual async Task<ActionResult<ApiResponse<IdResponse<TKey>>>> CreateAsync(
        [FromBody] TCreateDto dto,
        CancellationToken cancellationToken)
    {
        var id = await business.CreateAsync(dto, cancellationToken);
        return Ok(ApiResponse<IdResponse<TKey>>.Ok(new IdResponse<TKey>(id), "Tao du lieu thanh cong."));
    }

    [HttpPut("{id}")]
    public virtual async Task<ActionResult<ApiResponse<object?>>> UpdateAsync(
        [FromRoute] TKey id,
        [FromBody] TUpdateDto dto,
        CancellationToken cancellationToken)
    {
        await business.UpdateAsync(id, dto, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Cap nhat du lieu thanh cong."));
    }

    // Deletion is opt-in: every concrete controller must declare its permission.
    // Yêu cầu phiên bản khi xóa để thao tác trên bản dữ liệu cũ không xóa nhầm thay đổi mới.
    protected async Task<ActionResult<ApiResponse<object?>>> DeleteCoreAsync(
        [FromRoute] TKey id,
        [FromQuery] string? rowVersion,
        CancellationToken cancellationToken)
    {
        await business.DeleteAsync(id, rowVersion, cancellationToken);
        return Ok(ApiResponse<object?>.Ok(null, "Xoa du lieu thanh cong."));
    }
}
