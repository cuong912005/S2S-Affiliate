using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Services;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Dictionaries;
using S2S.Core.Dictionary.Interfaces;
using S2S.Core.Model.Dictionaries;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;

namespace S2S.Core.Dictionary.Services;

public sealed class ProductDictionary
    : BaseBusiness<ProductEntity, Guid, CreateProductRequest, UpdateProductRequest, ProductView>, IProductDictionary
{
    private readonly IProductRepository _repository;
    private readonly IUserContext _userContext;

    public ProductDictionary(
        IProductRepository repository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext)
        : base(repository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _repository = repository;
        _userContext = userContext;
    }
    protected override ProductEntity CreateEntity(CreateProductRequest dto) => new()
    {
        Id = Guid.NewGuid(),
        AdvertiserId = RequireUserId(),
        Sku = dto.Sku.Trim(),
        Name = dto.Name.Trim(),
        Description = Clean(dto.Description),
        Category = Clean(dto.Category),
        UnitPrice = dto.UnitPrice,
        Currency = dto.Currency.Trim().ToUpperInvariant(),
        ImageUrl = Clean(dto.ImageUrl),
        ProductUrl = Clean(dto.ProductUrl),
        IsActive = dto.IsActive
    };

    protected override void ApplyUpdate(ProductEntity entity, UpdateProductRequest dto)
    {
        entity.Sku = dto.Sku.Trim();
        entity.Name = dto.Name.Trim();
        entity.Description = Clean(dto.Description);
        entity.Category = Clean(dto.Category);
        entity.UnitPrice = dto.UnitPrice;
        entity.Currency = dto.Currency.Trim().ToUpperInvariant();
        entity.ImageUrl = Clean(dto.ImageUrl);
        entity.ProductUrl = Clean(dto.ProductUrl);
        entity.IsActive = dto.IsActive;
    }

    protected override ProductView ToViewDto(ProductEntity entity) => new(
        entity.Id, entity.AdvertiserId, entity.Sku, entity.Name, entity.Description,
        entity.Category, entity.UnitPrice, entity.Currency, entity.ImageUrl,
        entity.ProductUrl, entity.IsActive, entity.CreatedAt, entity.UpdatedAt)
        { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };

    // Lấy danh sách sản phẩm theo nhà quảng cáo.
    public override Task<S2S.SharedKernel.Results.PagedResult<ProductView>> GetPagedAsync(
        QueryFilter filter, CancellationToken cancellationToken = default)
        => base.GetPagedAsync(WithOwner(filter), cancellationToken);

    protected override Task AuthorizeReadAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeUpdateAsync(Guid id, UpdateProductRequest dto, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeDeleteAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);

    // SKU chỉ cần duy nhất trong phạm vi Advertiser vì các nhà bán có thể dùng cùng mã.
    protected override async Task ValidateCreateAsync(CreateProductRequest dto, CancellationToken cancellationToken)
    {
        Validate(dto.Sku, dto.Name, dto.UnitPrice, dto.Currency, dto.ImageUrl, dto.ProductUrl);
        if (await _repository.GetByAdvertiserAndSkuAsync(RequireUserId(), dto.Sku.Trim(), cancellationToken) is not null)
        {
            throw DomainException.Conflict("product_sku_exists", "Ma SKU da ton tai.");
        }
    }

    // Kiểm tra dữ liệu cập nhật và SKU trùng trước khi lưu.
    protected override async Task ValidateUpdateAsync(Guid id, UpdateProductRequest dto, CancellationToken cancellationToken)
    {
        Validate(dto.Sku, dto.Name, dto.UnitPrice, dto.Currency, dto.ImageUrl, dto.ProductUrl);
        var entity = await _repository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("product_not_found", "Khong tim thay san pham.");
        var duplicate = await _repository.GetByAdvertiserAndSkuAsync(entity.AdvertiserId, dto.Sku.Trim(), cancellationToken);
        if (duplicate is not null && duplicate.Id != id)
        {
            throw DomainException.Conflict("product_sku_exists", "Ma SKU da ton tai.");
        }
    }

    // Ẩn sản phẩm ngoài quyền sở hữu bằng lỗi không tìm thấy để không lộ danh mục đối tác.
    private async Task EnsureOwnerAsync(Guid id, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return;
        }

        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null || entity.AdvertiserId != RequireUserId())
        {
            throw DomainException.NotFound("product_not_found", "Khong tim thay san pham.");
        }
    }

    private QueryFilter WithOwner(QueryFilter filter)
    {
        if (IsAdmin())
        {
            return filter;
        }

        return filter with { Conditions = filter.Conditions.Concat([new FilterCondition(nameof(ProductEntity.AdvertiserId), FilterOperator.Equal, RequireUserId())]).ToArray() };
    }

    private Guid RequireUserId() => _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.");
    private bool IsAdmin() => Enum.TryParse<SystemRole>(_userContext.Role, true, out var role) && role == SystemRole.Admin;
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Validate(string sku, string name, decimal price, string currency, string? imageUrl, string? productUrl)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new DomainException("product_sku_required", "Ma SKU khong duoc de trong.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("product_name_required", "Ten san pham khong duoc de trong.");
        }

        if (price < 0)
        {
            throw new DomainException("invalid_product_price", "Gia san pham khong duoc am.");
        }

        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length is < 3 or > 10)
        {
            throw new DomainException("invalid_currency", "Ma tien te khong hop le.");
        }

        ValidateUrl(imageUrl, "invalid_image_url");
        ValidateUrl(productUrl, "invalid_product_url");
    }

    private static void ValidateUrl(string? value, string code)
    {
        if (!string.IsNullOrWhiteSpace(value) && (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            throw new DomainException(code, "Duong dan khong hop le.");
        }
    }
}
