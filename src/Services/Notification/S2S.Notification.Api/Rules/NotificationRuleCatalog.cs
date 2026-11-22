using S2S.Contracts.Notifications;

namespace S2S.Notification.Api.Rules;

public sealed class NotificationRuleCatalog
{
    private static readonly IReadOnlyList<NotificationRuleCatalogItem> Items =
    [
        new("category", "campaign", "Tham gia chiến dịch", true, true, "info", false, ["campaignIds"]),
        new("category", "dispute", "Khiếu nại", true, true, "info", false, ["campaignIds"]),
        new("category", "conversion", "Chuyển đổi", true, true, "info", false, ["minOrderAmount", "campaignIds"]),
        new("category", "fraud", "Gian lận", true, true, "warning", false, ["minRiskScore", "decisions", "campaignIds"]),
        new("category", "reconciliation", "Đối soát", true, true, "info", false, ["campaignIds"]),
        new("category", "report", "Xuất báo cáo", true, true, "info", false, []),
        new("category", "invoice", "Hóa đơn", true, true, "info", false, []),
        new("category", "security", "Bảo mật", true, true, "info", true, [])
    ];

    public IReadOnlyList<NotificationRuleCatalogItem> GetAll() => Items;

    public NotificationRuleCatalogItem GetCategory(string category) =>
        Items.FirstOrDefault(item => string.Equals(item.ScopeKey, category, StringComparison.OrdinalIgnoreCase))
        ?? new NotificationRuleCatalogItem("category", category, category, true, true, "info", false, []);

    // Catalog giới hạn loại rule và trường điều kiện để cấu hình người dùng không vượt chính sách hệ thống.
    public NotificationRuleCatalogItem Validate(string scopeType, string scopeKey, string minimumSeverity, IEnumerable<string> conditionKeys)
    {
        if (scopeType is not ("category" or "event"))
        {
            throw new ArgumentException("scopeType must be category or event.");
        }

        if (string.IsNullOrWhiteSpace(scopeKey) || scopeKey.Length > 100)
        {
            throw new ArgumentException("scopeKey is invalid.");
        }

        _ = NotificationRuleEvaluator.SeverityRank(minimumSeverity);
        var category = scopeType == "category" ? scopeKey : scopeKey.Split('.', 2)[0];
        var item = GetCategory(category);
        var unsupported = conditionKeys.Except(item.SupportedConditions, StringComparer.OrdinalIgnoreCase).ToArray();
        if (unsupported.Length > 0)
        {
            throw new ArgumentException($"Unsupported conditions: {string.Join(", ", unsupported)}.");
        }

        return item;
    }
}
