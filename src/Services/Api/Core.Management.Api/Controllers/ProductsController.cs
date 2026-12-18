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

[Route("api/v1/dictionaries/products")]
[AuthorizeRole(nameof(SystemRole.Admin), nameof(SystemRole.Advertiser))]
[AuthorizePermission(Permissions.Products.Read)]
public sealed class ProductsController(IProductDictionary dictionary)
    : BaseRestController<ProductEntity, Guid, CreateProductRequest, UpdateProductRequest, ProductView, IProductDictionary>(dictionary)
{
    // Thêm sản phẩm vào danh mục của nhà quảng cáo.
    [HttpPost]
    [AuthorizePermission(Permissions.Products.Create)]
    public override Task<ActionResult<ApiResponse<IdResponse<Guid>>>> CreateAsync(CreateProductRequest dto, CancellationToken cancellationToken)
        => base.CreateAsync(dto, cancellationToken);

    // Cập nhật thông tin sản phẩm trong danh mục.
    [HttpPut("{id}")]
    [AuthorizePermission(Permissions.Products.Update)]
    public override Task<ActionResult<ApiResponse<object?>>> UpdateAsync(Guid id, UpdateProductRequest dto, CancellationToken cancellationToken)
        => base.UpdateAsync(id, dto, cancellationToken);

    // Xóa có phiên bản để không làm mất thay đổi danh mục đang được một màn hình khác lưu.
    [HttpDelete("{id}")]
    [AuthorizePermission(Permissions.Products.Delete)]
    public Task<ActionResult<ApiResponse<object?>>> DeleteAsync(Guid id, [FromQuery] string? rowVersion, CancellationToken cancellationToken)
        => DeleteCoreAsync(id, rowVersion, cancellationToken);
}
