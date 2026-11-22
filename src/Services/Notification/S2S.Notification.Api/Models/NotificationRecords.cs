namespace S2S.Notification.Api.Models;

// Tách quyết định lưu và realtime để có thông báo trong hộp thư mà không bắt buộc phát trực tiếp.
public sealed record StoredNotification(
    Guid Id,
    Guid RecipientUserId,
    Guid SourceEventId,
    string IdempotencyKey,
    string EventType,
    string Category,
    string Severity,
    string Title,
    string Body,
    string? ActionUrl,
    string DataJson,
    DateTime OccurredAt,
    DateTime CreatedAt,
    DateTime? ReadAt);

public sealed record StoredNotificationRule(
    Guid Id,
    Guid UserId,
    string ScopeType,
    string ScopeKey,
    bool InAppEnabled,
    bool RealtimeEnabled,
    string MinimumSeverity,
    string ConditionsJson,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record RenderedNotification(string Title, string Body);

public sealed record NotificationDecision(bool Persist, bool Realtime, string? FilterReason);
