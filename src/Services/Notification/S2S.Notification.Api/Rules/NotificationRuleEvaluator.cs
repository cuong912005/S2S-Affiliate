using System.Globalization;
using System.Text.Json;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Models;

namespace S2S.Notification.Api.Rules;

public sealed class NotificationRuleEvaluator(NotificationRuleCatalog catalog)
{
    // Thông báo bắt buộc được ưu tiên trước lựa chọn cá nhân để không bị rule tắt bỏ.
    public NotificationDecision Evaluate(NotificationRequestedV1 request, StoredNotificationRule? rule)
    {
        var defaults = catalog.GetCategory(request.Category);
        if (request.Mandatory || defaults.Mandatory)
        {
            return new NotificationDecision(true, true, null);
        }

        var inApp = rule?.InAppEnabled ?? defaults.DefaultInAppEnabled;
        var realtime = rule?.RealtimeEnabled ?? defaults.DefaultRealtimeEnabled;
        var minimumSeverity = rule?.MinimumSeverity ?? defaults.DefaultMinimumSeverity;
        if (!inApp)
        {
            return new NotificationDecision(false, false, "in_app_disabled");
        }

        if (SeverityRank(request.Severity) < SeverityRank(minimumSeverity))
        {
            return new NotificationDecision(false, false, "below_minimum_severity");
        }

        if (rule is not null && !MatchesConditions(request, rule.ConditionsJson))
        {
            return new NotificationDecision(false, false, "conditions_not_matched");
        }

        return new NotificationDecision(true, realtime, null);
    }

    public static int SeverityRank(string value) => value.ToLowerInvariant() switch
    {
        "info" => 0,
        "warning" => 1,
        "critical" => 2,
        _ => throw new ArgumentException("Severity must be info, warning or critical.")
    };

    private static bool MatchesConditions(NotificationRequestedV1 request, string conditionsJson)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(conditionsJson) ? "{}" : conditionsJson);
        var conditions = document.RootElement;
        if (conditions.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (conditions.TryGetProperty("minOrderAmount", out var minAmount)
            && (!TryDecimal(request.TemplateData, "orderAmount", out var amount) || amount < minAmount.GetDecimal()))
        {
            return false;
        }

        if (conditions.TryGetProperty("minRiskScore", out var minRisk)
            && (!TryDecimal(request.TemplateData, "riskScore", out var risk) || risk < minRisk.GetDecimal()))
        {
            return false;
        }

        if (!MatchesList(conditions, "campaignIds", request.TemplateData, "campaignId")
            || !MatchesList(conditions, "decisions", request.TemplateData, "decision"))
        {
            return false;
        }

        return true;
    }

    private static bool TryDecimal(IReadOnlyDictionary<string, string?> data, string key, out decimal value)
    {
        value = default;
        return data.TryGetValue(key, out var raw)
            && decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static bool MatchesList(
        JsonElement conditions,
        string conditionKey,
        IReadOnlyDictionary<string, string?> data,
        string dataKey)
    {
        if (!conditions.TryGetProperty(conditionKey, out var allowed))
        {
            return true;
        }

        if (allowed.ValueKind != JsonValueKind.Array || !data.TryGetValue(dataKey, out var actual) || actual is null)
        {
            return false;
        }

        return allowed.EnumerateArray().Any(item =>
            string.Equals(item.GetString(), actual, StringComparison.OrdinalIgnoreCase));
    }
}
