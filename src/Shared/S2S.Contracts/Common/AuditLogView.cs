using S2S.SharedKernel.Enums;

namespace S2S.Contracts.Common;

// Giữ actor và correlation cùng snapshot để truy vết một thay đổi xuyên các bước xử lý.
public sealed record AuditLogView(
    Guid Id,
    Guid? ActorId,
    SystemRole? ActorRole,
    AuditAction Action,
    string ObjectType,
    string ObjectId,
    string? BeforeJson,
    string? AfterJson,
    string? IpAddress,
    string? UserAgent,
    string CorrelationId,
    DateTime CreatedAt);
