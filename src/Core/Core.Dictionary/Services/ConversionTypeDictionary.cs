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

public sealed class ConversionTypeDictionary
    : BaseBusiness<ConversionTypeEntity, Guid, CreateConversionTypeRequest, UpdateConversionTypeRequest, ConversionTypeView>, IConversionTypeDictionary
{
    private readonly IConversionTypeRepository _repository;
    private readonly IUserContext _userContext;

    public ConversionTypeDictionary(
        IConversionTypeRepository repository,
        IAuditLogRepository auditLogRepository,
        IUnitOfWorkFactory unitOfWorkFactory,
        IUserContext userContext)
        : base(repository, auditLogRepository, unitOfWorkFactory, userContext)
    {
        _repository = repository;
        _userContext = userContext;
    }
    protected override ConversionTypeEntity CreateEntity(CreateConversionTypeRequest dto) => new()
    {
        Id = Guid.NewGuid(),
        AdvertiserId = RequireUserId(),
        Code = dto.Code.Trim().ToLowerInvariant(),
        Name = dto.Name.Trim(),
        Description = Clean(dto.Description),
        Category = dto.Category.Trim(),
        AttributionWindowDays = dto.AttributionWindowDays,
        DefaultValue = dto.DefaultValue,
        Currency = NormalizeCurrency(dto.Currency),
        IsActive = dto.IsActive
    };

    protected override void ApplyUpdate(ConversionTypeEntity entity, UpdateConversionTypeRequest dto)
    {
        entity.Code = dto.Code.Trim().ToLowerInvariant();
        entity.Name = dto.Name.Trim();
        entity.Description = Clean(dto.Description);
        entity.Category = dto.Category.Trim();
        entity.AttributionWindowDays = dto.AttributionWindowDays;
        entity.DefaultValue = dto.DefaultValue;
        entity.Currency = NormalizeCurrency(dto.Currency);
        entity.IsActive = dto.IsActive;
    }

    protected override ConversionTypeView ToViewDto(ConversionTypeEntity entity) => new(
        entity.Id, entity.AdvertiserId, entity.Code, entity.Name, entity.Description,
        entity.Category, entity.AttributionWindowDays, entity.DefaultValue,
        entity.Currency, entity.IsActive, entity.CreatedAt, entity.UpdatedAt)
        { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };

    // Lấy danh sách loại chuyển đổi theo nhà quảng cáo.
    public override Task<S2S.SharedKernel.Results.PagedResult<ConversionTypeView>> GetPagedAsync(
        QueryFilter filter, CancellationToken cancellationToken = default)
        => base.GetPagedAsync(WithOwner(filter), cancellationToken);

    protected override Task AuthorizeReadAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeUpdateAsync(Guid id, UpdateConversionTypeRequest dto, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);
    protected override Task AuthorizeDeleteAsync(Guid id, CancellationToken cancellationToken) => EnsureOwnerAsync(id, cancellationToken);

    // Kiểm tra mã loại có trùng trong danh mục của nhà quảng cáo hay không.
    protected override async Task ValidateCreateAsync(CreateConversionTypeRequest dto, CancellationToken cancellationToken)
    {
        Validate(dto.Code, dto.Name, dto.Category, dto.AttributionWindowDays, dto.DefaultValue, dto.Currency);
        if (await _repository.GetByAdvertiserAndCodeAsync(RequireUserId(), dto.Code.Trim(), cancellationToken) is not null)
        {
            throw DomainException.Conflict("conversion_type_code_exists", "Ma loai chuyen doi da ton tai.");
        }
    }

    // Kiểm tra dữ liệu cập nhật và mã loại trùng trước khi lưu.
    protected override async Task ValidateUpdateAsync(Guid id, UpdateConversionTypeRequest dto, CancellationToken cancellationToken)
    {
        Validate(dto.Code, dto.Name, dto.Category, dto.AttributionWindowDays, dto.DefaultValue, dto.Currency);
        var entity = await _repository.GetByIdAsync(id, cancellationToken)
            ?? throw DomainException.NotFound("conversion_type_not_found", "Khong tim thay loai chuyen doi.");
        var duplicate = await _repository.GetByAdvertiserAndCodeAsync(entity.AdvertiserId, dto.Code.Trim(), cancellationToken);
        if (duplicate is not null && duplicate.Id != id)
        {
            throw DomainException.Conflict("conversion_type_code_exists", "Ma loai chuyen doi da ton tai.");
        }
    }

    private async Task EnsureOwnerAsync(Guid id, CancellationToken cancellationToken)
    {
        if (IsAdmin())
        {
            return;
        }

        var entity = await _repository.GetByIdAsync(id, cancellationToken);
        if (entity is null || entity.AdvertiserId != RequireUserId())
        {
            throw DomainException.NotFound("conversion_type_not_found", "Khong tim thay loai chuyen doi.");
        }
    }

    // Thêm phạm vi sở hữu ở server để bộ lọc client không đọc danh mục của Advertiser khác.
    private QueryFilter WithOwner(QueryFilter filter)
    {
        if (IsAdmin())
        {
            return filter;
        }

        return filter with { Conditions = filter.Conditions.Concat([new FilterCondition(nameof(ConversionTypeEntity.AdvertiserId), FilterOperator.Equal, RequireUserId())]).ToArray() };
    }

    private Guid RequireUserId() => _userContext.UserId ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.");
    private bool IsAdmin() => Enum.TryParse<SystemRole>(_userContext.Role, true, out var role) && role == SystemRole.Admin;
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? NormalizeCurrency(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private static void Validate(string code, string name, string category, int windowDays, decimal? defaultValue, string? currency)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("conversion_type_code_required", "Ma loai chuyen doi khong duoc de trong.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("conversion_type_name_required", "Ten loai chuyen doi khong duoc de trong.");
        }

        if (string.IsNullOrWhiteSpace(category))
        {
            throw new DomainException("conversion_type_category_required", "Nhom chuyen doi khong duoc de trong.");
        }

        if (windowDays is < 1 or > 365)
        {
            throw new DomainException("invalid_attribution_window", "Cua so ghi nhan phai tu 1 den 365 ngay.");
        }

        if (defaultValue < 0)
        {
            throw new DomainException("invalid_default_value", "Gia tri mac dinh khong duoc am.");
        }

        if (!string.IsNullOrWhiteSpace(currency) && currency.Trim().Length is < 3 or > 10)
        {
            throw new DomainException("invalid_currency", "Ma tien te khong hop le.");
        }
    }
}
