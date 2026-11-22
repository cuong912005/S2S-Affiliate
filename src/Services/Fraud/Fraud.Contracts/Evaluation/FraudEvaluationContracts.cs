using S2S.SharedKernel.Enums;

namespace S2S.Fraud.Contracts.Evaluation;

// Giữ bằng chứng rule cùng điểm rủi ro để quyết định chặn có thể được giải thích khi rà soát.
public sealed record FraudEvaluationRequest(
    string ObjectType,
    Guid ObjectId,
    Guid? CampaignId,
    Guid? PublisherId,
    string? IpAddress,
    string? UserAgent,
    decimal? OrderAmount,
    DateTime OccurredAt,
    IReadOnlyDictionary<string, string>? Metadata);

public sealed record FraudEvaluationResponse(
    FraudDecision Decision,
    decimal RiskScore,
    IReadOnlyList<string> MatchedRules,
    string? Reason);

public sealed record FraudRuleSnapshot(
    Guid RuleId,
    string Name,
    string ConditionExpression,
    string Action,
    decimal RiskScore,
    FraudRuleStatus Status,
    int Priority);
