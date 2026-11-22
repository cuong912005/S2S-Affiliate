using S2S.Contracts.Postbacks;

namespace S2S.Contracts.Integrations;

public sealed record CreateIntegrationSessionRequest(string IdempotencyKey, int ExpiresInMinutes = 60);
public sealed record IntegrationSessionView(Guid Id, Guid CampaignId, string CampaignCode, DateTime CreatedAt,
    DateTime ExpiresAt, bool Revoked, string Protocol, string CommissionType, decimal CommissionValue);
// Khóa có thể vắng khi phát lại yêu cầu vì secret chỉ cần được tiết lộ lúc tạo phiên.
public sealed record IntegrationSessionCreated(IntegrationSessionView Session, string? ApiKey, string? Secret, bool Replayed);
public sealed record CreateSandboxClickRequest(string IdempotencyKey);
public sealed record SandboxClickView(Guid Id, Guid SessionId, string ClickCode, DateTime ClickedAt);
public sealed record IntegrationStep(string Name, bool Passed, string Code);
public sealed record SandboxPostbackResult(bool Accepted, Guid? OrderId, string Code, decimal? CommissionAmount,
    string? Currency, IReadOnlyList<IntegrationStep> Steps, Guid AttemptId);
public sealed record PostbackAttemptSearch(int PageIndex = 1, int PageSize = 20, Guid? SessionId = null,
    string? Code = null, DateTime? From = null, DateTime? To = null);
public sealed record PostbackAttemptView(Guid Id, Guid CampaignId, Guid? SessionId, string Environment,
    string Code, bool Accepted, string CorrelationId, string? OrderReference, long DurationMs, DateTime OccurredAt);
public sealed record IntegrationPage<T>(IReadOnlyList<T> Items, long TotalItems, int PageIndex, int PageSize);
