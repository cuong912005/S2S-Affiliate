using System.Text.Json;

namespace S2S.Core.Business.PublisherAudit;

public static class AuditPayloadRedactor
{
    // Mặc định ẩn trường từ dữ liệu cũ và DTO tương lai. Văn bản tự do và dữ liệu lồng nhau luôn được giữ riêng tư.
    private static readonly HashSet<string> IdFields = new(StringComparer.OrdinalIgnoreCase)
        { "id", "campaignId", "publisherId", "advertiserId", "conversionId", "invoiceId", "productId", "conversionTypeId" };
    private static readonly HashSet<string> NumberFields = new(StringComparer.OrdinalIgnoreCase)
        { "orderAmount", "commissionAmount", "refundedAmount", "totalAmount", "commissionValue", "quantity", "unitPrice" };
    private static readonly HashSet<string> EnumFields = new(StringComparer.OrdinalIgnoreCase)
        { "status", "role", "commissionType", "participationMode" };
    private static readonly HashSet<string> EnumValues = new(StringComparer.OrdinalIgnoreCase)
        { "Pending", "Approved", "Rejected", "Fraud", "Paid", "Cancelled", "Refunded", "PartiallyRefunded", "Draft", "Issued",
          "Active", "Paused", "Ended", "Disabled", "Suspended", "Left", "Admin", "Advertiser", "Publisher", "Percent", "Fixed", "Open", "ApprovalRequired" };

    // Chỉ công khai trường trong danh sách cho phép để payload cũ hoặc trường mới không làm lộ dữ liệu.
    public static JsonElement? Redact(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var safe = new Dictionary<string, JsonElement>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return JsonSerializer.SerializeToElement(safe);
            foreach (var field in doc.RootElement.EnumerateObject())
            {
                var value = field.Value;
                var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (IdFields.Contains(field.Name) && (value.ValueKind == JsonValueKind.Null || Guid.TryParse(text, out _)) ||
                    NumberFields.Contains(field.Name) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _) ||
                    EnumFields.Contains(field.Name) && (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is >= 0 and <= 100 || text is not null && EnumValues.Contains(text)) ||
                    field.Name.Equals("currency", StringComparison.OrdinalIgnoreCase) && text is { Length: >= 3 and <= 10 } && text.All(ch => ch is >= 'A' and <= 'Z'))
                    safe[field.Name] = value.Clone();
            }
        }
        catch (JsonException) { /* Dữ liệu lịch sử sai định dạng tiếp tục được che. */ }
        return JsonSerializer.SerializeToElement(safe);
    }
}
