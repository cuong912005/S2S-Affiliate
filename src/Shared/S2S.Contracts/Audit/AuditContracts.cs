using System.Text.Json;

namespace S2S.Contracts.Audit;

// Danh sách audit tách khỏi payload chi tiết để truy vấn trang không phải chuyển các snapshot lớn.
public sealed record AuditLogView(Guid Id, Guid? ActorId, string ActorRole, string Action, string ObjectType,
    string ObjectId, string? CorrelationId, DateTime CreatedAt);

// Dữ liệu trả về chỉ chứa các trường đã chọn để công khai. JSON nội bộ nguyên gốc được giữ riêng.
public sealed record AuditLogDetailView(AuditLogView Log, JsonElement? Before, JsonElement? After,
    bool PayloadIsRedacted = true);
