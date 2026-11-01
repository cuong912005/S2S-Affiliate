namespace S2S.Contracts.Events;

public sealed record FraudReviewResolvedV1(Guid EventId,Guid CommandId,Guid ReviewId,Guid ObjectId,string ObjectType,
    Guid ActorId,string Resolution,string Action,string? ExpectedConversionVersion,DateTime OccurredAt,string? CorrelationId,int SchemaVersion=1);
public sealed record FraudReviewAppliedV1(Guid EventId,Guid CommandId,Guid ReviewId,Guid ObjectId,
    string ApplicationStatus,string ResultCode,DateTime OccurredAt,string? CorrelationId,int SchemaVersion=1);
