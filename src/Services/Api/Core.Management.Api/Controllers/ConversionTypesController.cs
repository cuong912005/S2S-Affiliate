using Microsoft.AspNetCore.Mvc;
using S2S.Contracts.Common;
using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Controllers;
using S2S.Core.Dictionary.Interfaces;
using S2S.Core.Model.Dictionaries;
using S2S.Security.Authorization;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Management.Api.Controllers;

[Route("api/v1/dictionaries/conversion-types")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission(Permissions.ConversionTypes.Read)]
public sealed class ConversionTypesController(IConversionTypeDictionary dictionary)
    : BaseRestController<ConversionTypeEntity, Guid, CreateConversionTypeRequest, UpdateConversionTypeRequest, ConversionTypeView, IConversionTypeDictionary>(dictionary)
{
    // Tạo loại chuyển đổi trong danh mục.
    [HttpPost]
    [AuthorizePermission(Permissions.ConversionTypes.Create)]
    public override Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(CreateConversionTypeRequest dto, CancellationToken cancellationToken)
        => base.CreateAsync(dto, cancellationToken);

    // Cập nhật thông tin loại chuyển đổi.
    [HttpPut("{id}")]
    [AuthorizePermission(Permissions.ConversionTypes.Update)]
    public override Task<ActionResult<ApiResponse<object?>>> UpdateAsync(Guid id, UpdateConversionTypeRequest dto, CancellationToken cancellationToken)
        => base.UpdateAsync(id, dto, cancellationToken);

    // Mang row version khi xóa để không loại bỏ danh mục vừa được một phiên khác cập nhật.
    [HttpDelete("{id}")]
    [AuthorizePermission(Permissions.ConversionTypes.Delete)]
    public Task<ActionResult<ApiResponse<object?>>> DeleteAsync(Guid id, [FromQuery] string? rowVersion, CancellationToken cancellationToken)
        => DeleteCoreAsync(id, rowVersion, cancellationToken);
}
