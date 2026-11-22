using System.Text.Json;

namespace S2S.Contracts.Audit;

// Danh sách audit tách khỏi payload chi tiết để truy vấn trang không phải chuyển các snapshot lớn.
public sealed record AuditLogView(Guid Id, Guid? ActorId, string ActorRole, string Action, string ObjectType,
    string ObjectId, string? CorrelationId, DateTime CreatedAt);

// The payloads are a safe projection, never the stored internal JSON.
public sealed record AuditLogDetailView(AuditLogView Log, JsonElement? Before, JsonElement? After,
    bool PayloadIsRedacted = true);
