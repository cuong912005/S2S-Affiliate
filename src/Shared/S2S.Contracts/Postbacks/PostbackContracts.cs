namespace S2S.Contracts.Postbacks;

public sealed record PostbackProductItemRequest(
    Guid? ProductId,
    string? Sku,
    string? Name,
    string? Category,
    int Quantity,
    decimal UnitPrice,
    decimal DiscountAmount = 0,
    string? Currency = null);

// Timestamp và chữ ký xác thực lần gửi; OrderId giữ danh tính đơn khi đối tác retry.
public sealed record PostbackConversionRequest(
    string ClickId,
    string OrderId,
    decimal OrderAmount,
    string Currency,
    string Status,
    DateTime ConvertedAt,
    string Signature,
    long Timestamp,
    string? MetadataJson,
    Guid? ConversionTypeId = null,
    Guid? ProductId = null,
    string? ProductSku = null,
    string? ProductName = null,
    int Quantity = 1,
    decimal? UnitPrice = null,
    IReadOnlyList<PostbackProductItemRequest>? Items = null);

public sealed record PostbackConversionResponse(
    bool Accepted,
    Guid? ConversionId,
    string Code,
    string Message,
    int ItemCount = 0);

public sealed record TestPostbackRequest(
    Guid CampaignId,
    PostbackConversionRequest Payload);
