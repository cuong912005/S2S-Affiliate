using S2S.Contracts.Common;

namespace S2S.Contracts.Dictionaries;

// Yêu cầu tạo không nhận Advertiser ID để quyền sở hữu được xác định từ phiên đã đăng nhập.
public sealed record CreateProductRequest(
    string Sku,
    string Name,
    string? Description,
    string? Category,
    decimal UnitPrice,
    string Currency,
    string? ImageUrl,
    string? ProductUrl,
    bool IsActive = true);

public sealed record UpdateProductRequest(
    string Sku,
    string Name,
    string? Description,
    string? Category,
    decimal UnitPrice,
    string Currency,
    string? ImageUrl,
    string? ProductUrl,
    bool IsActive) : VersionedRequest;

public sealed record ProductView(
    Guid Id,
    Guid AdvertiserId,
    string Sku,
    string Name,
    string? Description,
    string? Category,
    decimal UnitPrice,
    string Currency,
    string? ImageUrl,
    string? ProductUrl,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt) : VersionedView;

public sealed record CreateConversionTypeRequest(
    string Code,
    string Name,
    string? Description,
    string Category,
    int AttributionWindowDays,
    decimal? DefaultValue,
    string? Currency,
    bool IsActive = true);

public sealed record UpdateConversionTypeRequest(
    string Code,
    string Name,
    string? Description,
    string Category,
    int AttributionWindowDays,
    decimal? DefaultValue,
    string? Currency,
    bool IsActive) : VersionedRequest;

public sealed record ConversionTypeView(
    Guid Id,
    Guid AdvertiserId,
    string Code,
    string Name,
    string? Description,
    string Category,
    int AttributionWindowDays,
    decimal? DefaultValue,
    string? Currency,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? UpdatedAt) : VersionedView;
