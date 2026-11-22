namespace S2S.Contracts.Events;

// Tách quyết định review khỏi kết quả áp dụng vì Core có thể từ chối do đơn hoặc quyền đã thay đổi.
public sealed record FraudReviewResolvedV1(Guid EventId,Guid CommandId,Guid ReviewId,Guid ObjectId,string ObjectType,
    Guid ActorId,string Resolution,string Action,string? ExpectedConversionVersion,DateTime OccurredAt,string? CorrelationId,int SchemaVersion=1);
public sealed record FraudReviewAppliedV1(Guid EventId,Guid CommandId,Guid ReviewId,Guid ObjectId,
    string ApplicationStatus,string ResultCode,DateTime OccurredAt,string? CorrelationId,int SchemaVersion=1);
