using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using S2S.Contracts.Postbacks;

namespace S2S.Core.Business.Postbacks;

internal static class PostbackPayloadFingerprint
{
    // Chuẩn hóa dữ liệu đơn để phân biệt retry hợp lệ với việc gửi lại cùng mã đơn nhưng đổi nội dung.
    public static string Compute(PostbackConversionRequest request)
    {
        var currency = request.Currency.Trim().ToUpperInvariant();
        var canonical = new
        {
            version = 1,
            clickId = request.ClickId,
            orderId = request.OrderId.Trim(),
            amount = Number(request.OrderAmount),
            currency,
            status = request.Status.ToLowerInvariant(),
            convertedAt = (request.ConvertedAt.Kind == DateTimeKind.Local
                ? request.ConvertedAt.ToUniversalTime()
                : DateTime.SpecifyKind(request.ConvertedAt, DateTimeKind.Utc)).ToString("O", CultureInfo.InvariantCulture),
            request.ConversionTypeId,
            request.ProductId,
            productSku = Clean(request.ProductSku),
            productName = Clean(request.ProductName),
            request.Quantity,
            unitPrice = request.UnitPrice is { } price ? Number(price) : null,
            items = (request.Items ?? []).Where(item => item is not null).Select(item => new
            {
                item.ProductId,
                sku = Clean(item.Sku),
                name = Clean(item.Name),
                category = Clean(item.Category),
                item.Quantity,
                unitPrice = Number(item.UnitPrice),
                discount = Number(item.DiscountAmount),
                currency = Clean(item.Currency)?.ToUpperInvariant() ?? currency
            }).ToArray()
        };
        // Transport timestamps/signatures/correlation and arbitrary metadata are
        // excluded: refreshing a signature must not change an order's identity.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical)))).ToLowerInvariant();
    }

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
