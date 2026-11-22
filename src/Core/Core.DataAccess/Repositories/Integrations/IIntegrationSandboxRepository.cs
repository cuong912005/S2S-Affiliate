using System.Data;
using S2S.Contracts.Integrations;
using S2S.Core.Model.Integrations;

namespace S2S.Core.DataAccess.Repositories.Integrations;

// Khóa tạo phiên và idempotency key giúp yêu cầu thử lại dùng lại đúng dữ liệu sandbox.
public interface IIntegrationSandboxRepository
{
    Task LockCreationAsync(Guid campaignId, Guid actorId, string key, IDbTransaction transaction, CancellationToken ct);
    Task<IntegrationSessionEntity?> FindSessionAsync(Guid campaignId, Guid actorId, string key, IDbTransaction transaction, CancellationToken ct);
    Task InsertSessionAsync(IntegrationSessionEntity session, IDbTransaction transaction, CancellationToken ct);
    Task<IntegrationSessionEntity?> GetSessionAsync(Guid id, IDbTransaction? transaction, CancellationToken ct);
    Task<IReadOnlyList<IntegrationSessionEntity>> ListSessionsAsync(Guid campaignId, CancellationToken ct);
    Task RevokeAsync(Guid id, IDbTransaction transaction, CancellationToken ct);
    Task<SandboxClickView> CreateClickAsync(Guid sessionId, string key, IDbTransaction transaction, CancellationToken ct);
    Task<SandboxClickView?> FindClickAsync(Guid sessionId, string code, IDbTransaction transaction, CancellationToken ct);
    Task<SandboxOrderRow?> FindOrderAsync(Guid sessionId, string orderId, IDbTransaction transaction, CancellationToken ct);
    Task InsertOrderAsync(Guid id, Guid sessionId, Guid clickId, string orderId, string payloadHash, decimal amount, decimal commission,
        string currency, IDbTransaction transaction, CancellationToken ct);
    Task AddAttemptAsync(PostbackAttemptView attempt, IDbTransaction? transaction, CancellationToken ct);
    Task<IntegrationPage<PostbackAttemptView>> SearchAttemptsAsync(Guid campaignId, PostbackAttemptSearch search, CancellationToken ct);
    Task PurgeExpiredAsync(CancellationToken ct);
}
