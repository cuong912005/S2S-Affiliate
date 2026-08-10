namespace S2S.Core.Business.Auditing;

public sealed record AuditContext(
    string Action,
    string ObjectType,
    string ObjectId,
    object? Before,
    object? After);
