using S2S.Contracts.Integrations;
using S2S.Contracts.Postbacks;

namespace S2S.Core.Business.Integrations;

// Luồng thử tích hợp dùng phiên riêng để không đưa dữ liệu kiểm thử vào đơn thật.
public interface IIntegrationSandboxBusiness
{
    Task<IntegrationSessionCreated> CreateSessionAsync(Guid campaignId, CreateIntegrationSessionRequest request, CancellationToken ct);
    Task<IReadOnlyList<IntegrationSessionView>> ListSessionsAsync(Guid campaignId, CancellationToken ct);
    Task RevokeSessionAsync(Guid sessionId, CancellationToken ct);
    Task<SandboxClickView> CreateClickAsync(Guid sessionId, CreateSandboxClickRequest request, CancellationToken ct);
    Task<SandboxPostbackResult> PostbackAsync(Guid sessionId, string apiKey, PostbackConversionRequest request, string correlationId, CancellationToken ct);
    Task<IntegrationPage<PostbackAttemptView>> SearchAttemptsAsync(Guid campaignId, PostbackAttemptSearch request, CancellationToken ct);
}
