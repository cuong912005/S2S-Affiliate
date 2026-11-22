namespace S2S.Core.Business.Auditing;

// Giữ cả ảnh trước và sau để truy vết nguyên nhân thay đổi dữ liệu.
public sealed record AuditContext(
    string Action,
    string ObjectType,
    string ObjectId,
    object? Before,
    object? After);
