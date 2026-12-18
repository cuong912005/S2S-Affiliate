using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using S2S.Contracts.Postbacks;
using S2S.Core.Model.Campaigns;
using S2S.Security.Signatures;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Postbacks;

/// <summary>Giao thức cũ đang triển khai, dùng chung cho sandbox và production, giữ nguyên chính sách ghi nhận chuyển đổi.</summary>
public static class LegacyPostbackProtocol
{
    public static string HashKey(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static void ValidateApiKey(string expectedHash, string apiKey)
    {
        if (!string.Equals(expectedHash, HashKey(apiKey), StringComparison.OrdinalIgnoreCase))
            throw new DomainException("invalid_api_key", "API key khong hop le.");
    }

    // Giới hạn tuổi chữ ký để giảm khả năng phát lại yêu cầu đã bị thu thập.
    public static void ValidateTimestamp(long timestamp, DateTimeOffset? now = null)
    {
        DateTimeOffset sentAt;
        try { sentAt = DateTimeOffset.FromUnixTimeSeconds(timestamp); }
        catch (ArgumentOutOfRangeException) { throw new DomainException("invalid_timestamp", "Timestamp khong hop le."); }
        if (((now ?? DateTimeOffset.UtcNow) - sentAt).Duration() > TimeSpan.FromMinutes(5))
            throw new DomainException("invalid_timestamp", "Timestamp qua cu hoac qua xa hien tai.");
    }

    public static void ValidateSignature(string secret, PostbackConversionRequest request, IHmacSignatureService hmac)
    {
        if (string.IsNullOrWhiteSpace(secret)) throw new DomainException("postback_secret_missing", "Chien dich chua cau hinh postback secret.");
        if (string.IsNullOrWhiteSpace(request.Signature) || !hmac.Verify(BuildSignaturePayload(request), request.Signature, secret))
            throw new DomainException("invalid_signature", "Chu ky postback khong hop le.");
    }

    // Đối chiếu tổng tiền và dòng hàng trước khi tính hoa hồng để không chấp nhận số liệu lệch.
    public static decimal ValidateAndCalculate(CampaignEntity campaign, PostbackConversionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ClickId) || request.ClickId.Length > 100 ||
            string.IsNullOrWhiteSpace(request.OrderId) || request.OrderId.Trim().Length > 120 ||
            string.IsNullOrWhiteSpace(request.Currency) || request.Currency.Trim().Length > 10)
            throw new DomainException("invalid_postback_reference", "Click, order hoac currency khong hop le.");
        if (!new[] { "success", "approved", "confirmed", "paid" }.Contains(request.Status, StringComparer.OrdinalIgnoreCase))
            throw new DomainException("unsupported_conversion_status", "Trang thai conversion chua duoc ho tro.");
        if (request.Quantity <= 0) throw new DomainException("invalid_quantity", "So luong san pham phai lon hon 0.");
        if (request.UnitPrice < 0) throw new DomainException("invalid_unit_price", "Don gia khong duoc am.");
        return campaign.CalculateCommission(request.OrderAmount);
    }

    // Giữ đúng thứ tự và định dạng trường để chữ ký khớp giao thức đối tác hiện hữu.
    public static string BuildSignaturePayload(PostbackConversionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ClickId) || string.IsNullOrWhiteSpace(request.OrderId) ||
            string.IsNullOrWhiteSpace(request.Currency) || string.IsNullOrWhiteSpace(request.Status))
            throw new DomainException("invalid_postback_reference", "Click, order, currency va status la bat buoc.");
        var legacy = string.Join("|", request.ClickId, request.OrderId,
            request.OrderAmount.ToString("0.##", CultureInfo.InvariantCulture), request.Currency.ToUpperInvariant(),
            request.Status.ToLowerInvariant(), request.Timestamp.ToString(CultureInfo.InvariantCulture));
        if (request.ConversionTypeId is null && request.ProductId is null && string.IsNullOrWhiteSpace(request.ProductSku) &&
            string.IsNullOrWhiteSpace(request.ProductName) && request.Quantity == 1 && request.UnitPrice is null &&
            (request.Items is null || request.Items.Count == 0)) return legacy;
        var extended = string.Join("|", legacy, request.ConversionTypeId, request.ProductId,
            request.ProductSku?.Trim(), request.ProductName?.Trim(), request.Quantity,
            request.UnitPrice?.ToString("0.##", CultureInfo.InvariantCulture));
        if (request.Items is null || request.Items.Count == 0) return extended;
        return extended + "|" + string.Join(";", request.Items.Select(item => string.Join(",", item.ProductId,
            item.Sku?.Trim(), item.Name?.Trim(), item.Category?.Trim(), item.Quantity,
            item.UnitPrice.ToString("0.##", CultureInfo.InvariantCulture),
            item.DiscountAmount.ToString("0.##", CultureInfo.InvariantCulture), item.Currency?.Trim().ToUpperInvariant())));
    }

    public static void ValidateItem(PostbackProductItemRequest item, string? sku, string? name, string currency)
    {
        if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(name))
            throw new DomainException("product_identity_required", "Moi dong hang phai co productId hoac SKU va ten san pham.");
        if (sku.Length > 100 || name.Length > 250 || (item.Category?.Trim().Length ?? 0) > 150 || currency.Length is < 3 or > 10)
            throw new DomainException("invalid_conversion_item_text", "SKU, ten, danh muc hoac ma tien te cua dong hang vuot qua gioi han.");
        if (item.Quantity <= 0 || item.UnitPrice < 0 || item.DiscountAmount < 0)
            throw new DomainException("invalid_conversion_item", "So luong, don gia hoac giam gia cua dong hang khong hop le.");
        if (item.DiscountAmount > item.Quantity * item.UnitPrice)
            throw new DomainException("invalid_item_discount", "Giam gia khong duoc lon hon thanh tien truoc giam.");
    }
}
