using System.Text.Json;

namespace S2S.Contracts.Notifications;

// Idempotency key chống thông báo trùng cho cùng nghiệp vụ dù sự kiện được giao nhiều lần.
public sealed record NotificationRequestedV1(
    Guid EventId,
    string IdempotencyKey,
    string EventType,
    string Category,
    string Severity,
    IReadOnlyCollection<Guid> RecipientUserIds,
    string TemplateCode,
    IReadOnlyDictionary<string, string?> TemplateData,
    string? ActionUrl,
    string? AggregateType,
    Guid? AggregateId,
    DateTime OccurredAt,
    string? CorrelationId,
    bool Mandatory = false);

public sealed record NotificationView(
    Guid Id,
    string EventType,
    string Category,
    string Severity,
    string Title,
    string Body,
    string? ActionUrl,
    IReadOnlyDictionary<string, string?> Data,
    DateTime OccurredAt,
    DateTime CreatedAt,
    DateTime? ReadAt);

public sealed record NotificationPage(
    IReadOnlyList<NotificationView> Items,
    string? NextCursor);

public sealed record NotificationUnreadCountView(long Count);

public sealed record NotificationRuleView(
    string ScopeType,
    string ScopeKey,
    bool InAppEnabled,
    bool RealtimeEnabled,
    string MinimumSeverity,
    JsonElement Conditions,
    bool IsDefault,
    bool Mandatory);

public sealed record UpsertNotificationRuleRequest(
    bool InAppEnabled,
    bool RealtimeEnabled,
    string MinimumSeverity,
    JsonElement Conditions);

public sealed record NotificationRuleCatalogItem(
    string ScopeType,
    string ScopeKey,
    string DisplayName,
    bool DefaultInAppEnabled,
    bool DefaultRealtimeEnabled,
    string DefaultMinimumSeverity,
    bool Mandatory,
    IReadOnlyCollection<string> SupportedConditions);
