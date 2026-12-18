using System.Data;
using S2S.Contracts.Integrations;
using S2S.Core.Model.Integrations;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Integrations;

public sealed class IntegrationSandboxRepository(IDbExecutor db) : IIntegrationSandboxRepository
{
    // Khóa theo chiến dịch, người tạo và yêu cầu để nhiều replica không tạo trùng phiên thử.
    public async Task LockCreationAsync(Guid campaignId, Guid actorId, string key, IDbTransaction transaction, CancellationToken ct) =>
        await db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@scope, 0))",
            new { scope = $"sandbox-session:{campaignId}:{actorId}:{key}" }, transaction, ct);

    public Task<IntegrationSessionEntity?> FindSessionAsync(Guid campaignId, Guid actorId, string key, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<IntegrationSessionEntity>("select * from integration_test_sessions where campaign_id=@campaignId and created_by=@actorId and idempotency_key=@key",
            new { campaignId, actorId, key }, transaction, ct);

    // Chèn phiên sandbox và cấu hình thời hạn của phiên.
    public async Task InsertSessionAsync(IntegrationSessionEntity session, IDbTransaction transaction, CancellationToken ct) =>
        await db.ExecuteCommandAsync("""
            insert into integration_test_sessions(id,campaign_id,idempotency_key,api_key_hash,secret,expires_at,revoked,
                commission_type,commission_value,created_at,created_by,is_deleted,expiry_minutes)
            values(@Id,@CampaignId,@IdempotencyKey,@ApiKeyHash,@Secret,@ExpiresAt,false,@CommissionType,@CommissionValue,@CreatedAt,@CreatedBy,false,@ExpiryMinutes)
            """, session, transaction, ct);

    public Task<IntegrationSessionEntity?> GetSessionAsync(Guid id, IDbTransaction? transaction, CancellationToken ct) =>
        db.QuerySingleAsync<IntegrationSessionEntity>("select * from integration_test_sessions where id=@id" + (transaction is null ? "" : " for update"), new { id }, transaction, ct);

    // Đọc các phiên sandbox theo chiến dịch.
    public Task<IReadOnlyList<IntegrationSessionEntity>> ListSessionsAsync(Guid campaignId, CancellationToken ct) =>
        db.QueryAsync<IntegrationSessionEntity>("select * from integration_test_sessions where campaign_id=@campaignId order by created_at desc limit 100", new { campaignId }, cancellationToken: ct);

    // Xóa secret khi thu hồi để khóa phiên không còn dùng được cho các lần thử tiếp theo.
    public async Task RevokeAsync(Guid id, IDbTransaction transaction, CancellationToken ct) =>
        await db.ExecuteCommandAsync("update integration_test_sessions set revoked=true,secret='' where id=@id", new { id }, transaction, ct);

    // Chèn lượt nhấp vào dữ liệu riêng của phiên sandbox.
    public Task<SandboxClickView> CreateClickAsync(Guid sessionId, string key, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<SandboxClickView>("""
            insert into sandbox_clicks(id,session_id,click_code,idempotency_key,clicked_at)
            values(@id,@sessionId,@code,@key,@now)
            on conflict(session_id,idempotency_key) do update set idempotency_key=excluded.idempotency_key
            returning id,session_id,click_code,clicked_at
            """, new { id = Guid.NewGuid(), sessionId, code = "sc_" + Guid.NewGuid().ToString("N"), key, now = DateTime.UtcNow }, transaction, ct)!;

    public Task<SandboxClickView?> FindClickAsync(Guid sessionId, string code, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<SandboxClickView>("select id,session_id,click_code,clicked_at from sandbox_clicks where session_id=@sessionId and click_code=@code", new { sessionId, code }, transaction, ct);

    public Task<SandboxOrderRow?> FindOrderAsync(Guid sessionId, string orderId, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<SandboxOrderRow>("select id,payload_hash,commission_amount,currency from sandbox_orders where session_id=@sessionId and order_id=@orderId", new { sessionId, orderId }, transaction, ct);

    // Chèn đơn thử và fingerprint vào bảng đơn sandbox.
    public async Task InsertOrderAsync(Guid id, Guid sessionId, Guid clickId, string orderId, string payloadHash, decimal amount, decimal commission,
        string currency, IDbTransaction transaction, CancellationToken ct) =>
        await db.ExecuteCommandAsync("""
            insert into sandbox_orders(id,session_id,click_id,order_id,payload_hash,order_amount,commission_amount,currency,created_at)
            values(@id,@sessionId,@clickId,@orderId,@payloadHash,@amount,@commission,@currency,@now)
            """, new { id, sessionId, clickId, orderId, payloadHash, amount, commission, currency, now = DateTime.UtcNow }, transaction, ct);

    // Ghi kết quả tiếp nhận postback vào bảng nhật ký tích hợp.
    public async Task AddAttemptAsync(PostbackAttemptView attempt, IDbTransaction? transaction, CancellationToken ct) =>
        await db.ExecuteCommandAsync("""
            insert into postback_attempts(id,campaign_id,session_id,environment,code,accepted,correlation_id,order_reference,duration_ms,occurred_at)
            values(@Id,@CampaignId,@SessionId,@Environment,@Code,@Accepted,@CorrelationId,@OrderReference,@DurationMs,@OccurredAt)
            """, attempt, transaction, ct);

    // Tra nhật ký postback theo chiến dịch, thời gian và bộ lọc.
    public async Task<IntegrationPage<PostbackAttemptView>> SearchAttemptsAsync(Guid campaignId, PostbackAttemptSearch search, CancellationToken ct)
    {
        const string where = """
            where campaign_id=@campaignId and occurred_at >= now()-interval '30 days'
            and (cast(@SessionId as uuid) is null or session_id=@SessionId)
            and (cast(@Code as text) is null or code=@Code)
            and (cast(@From as timestamptz) is null or occurred_at>=@From)
            and (cast(@To as timestamptz) is null or occurred_at<@To)
            """;
        var parameters = new { campaignId, search.SessionId, search.Code, search.From, search.To,
            skip = (search.PageIndex - 1) * search.PageSize, take = search.PageSize };
        var total = await db.QuerySingleAsync<long>("select count(*) from postback_attempts " + where, parameters, cancellationToken: ct);
        var rows = await db.QueryAsync<PostbackAttemptView>("select * from postback_attempts " + where + " order by occurred_at desc,id limit @take offset @skip", parameters, cancellationToken: ct);
        return new(rows, total, search.PageIndex, search.PageSize);
    }

    public async Task PurgeExpiredAsync(CancellationToken ct)
    {
        await db.ExecuteCommandAsync("delete from postback_attempts where id in (select id from postback_attempts where occurred_at < now()-interval '30 days' limit 10000)", cancellationToken: ct);
        await db.ExecuteCommandAsync("update integration_test_sessions set secret='' where secret<>'' and (revoked or expires_at<=now())", cancellationToken: ct);
        await db.ExecuteCommandAsync("delete from integration_test_sessions where id in (select id from integration_test_sessions where expires_at<now()-interval '30 days' limit 1000)", cancellationToken: ct);
    }
}
