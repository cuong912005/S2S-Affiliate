using System.Data;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories.Reconciliations;

public sealed class ReconciliationResolutionRecord
{
    public Guid Id { get; set; }
    public Guid ReconciliationId { get; set; }
    public Guid ItemId { get; set; }
    public string RequestHash { get; set; } = "";
    public string ResultJson { get; set; } = "";
}

public sealed class ReconciliationResolutionRepository(IDbExecutor db)
{
    public Task<ReconciliationEntity?> GetSessionAsync(Guid id, IDbTransaction? transaction, CancellationToken ct) =>
        db.QuerySingleAsync<ReconciliationEntity>("select * from reconciliations where id=@id and not is_deleted" + (transaction is null ? "" : " for share"), new { id }, transaction, ct);

    public Task<Guid?> GetAdvertiserAsync(Guid campaignId, IDbTransaction? transaction, CancellationToken ct) =>
        db.QuerySingleAsync<Guid?>("select advertiser_id from campaigns where id=@campaignId and not is_deleted", new { campaignId }, transaction, ct);

    public Task<ReconciliationItemEntity?> GetItemAsync(Guid sessionId, Guid itemId, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<ReconciliationItemEntity>("select * from reconciliation_items where id=@itemId and reconciliation_id=@sessionId and not is_deleted for share", new { itemId, sessionId }, transaction, ct);

    // Tuần tự hóa quyết định trên một dòng đối soát để không áp dụng hai hướng xử lý cùng lúc.
    public Task LockAsync(Guid sessionId, string key, Guid itemId, IDbTransaction transaction, CancellationToken ct) =>
        db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@keyLock,0)); select pg_advisory_xact_lock(hashtextextended(@itemLock,0));",
            new { keyLock = $"reconciliation-resolution:{sessionId:D}:{key}", itemLock = $"reconciliation-resolution-item:{itemId:D}" }, transaction, ct);

    public Task<ReconciliationResolutionRecord?> ByKeyAsync(Guid sessionId, string key, IDbTransaction? transaction, CancellationToken ct) =>
        db.QuerySingleAsync<ReconciliationResolutionRecord>("select * from reconciliation_resolutions where reconciliation_id=@sessionId and idempotency_key=@key", new { sessionId, key }, transaction, ct);

    public Task<ReconciliationResolutionRecord?> AppliedAsync(Guid itemId, IDbTransaction transaction, CancellationToken ct) =>
        db.QuerySingleAsync<ReconciliationResolutionRecord>("select * from reconciliation_resolutions where item_id=@itemId and status='Applied'", new { itemId }, transaction, ct);

    // Lưu quyết định và kết quả xử lý của một dòng đối soát.
    public Task InsertAsync(Guid id, Guid sessionId, Guid itemId, Guid? conversionId, string action, string? expectedVersion,
        string key, string hash, string status, string? errorCode, string resultJson, Guid actorId, DateTime createdAt, IDbTransaction transaction, CancellationToken ct) =>
        db.ExecuteCommandAsync("""
            insert into reconciliation_resolutions(id,reconciliation_id,item_id,conversion_id,action,expected_conversion_version,
              idempotency_key,request_hash,status,error_code,result_json,actor_id,created_at)
            values(@id,@sessionId,@itemId,@conversionId,@action,@expectedVersion,@key,@hash,@status,@errorCode,@resultJson,@actorId,@createdAt)
            """, new { id, sessionId, itemId, conversionId, action, expectedVersion, key, hash, status, errorCode, resultJson, actorId, createdAt }, transaction, ct);

    // Lấy dữ liệu phân trang các quyết định đã ghi của phiên.
    public async Task<PagedResult<ReconciliationResolutionRecord>> SearchAsync(Guid sessionId, int page, int size, Guid? itemId, string? status, CancellationToken ct)
    {
        const string where = "reconciliation_id=@sessionId and (@itemId is null or item_id=@itemId) and (@status is null or status=@status)";
        var args = new { sessionId, itemId, status, size, offset = (page - 1) * size };
        var rows = await db.QueryAsync<ReconciliationResolutionRecord>($"select * from reconciliation_resolutions where {where} order by created_at desc,id limit @size offset @offset", args, cancellationToken: ct);
        var total = await db.QuerySingleAsync<long>($"select count(*) from reconciliation_resolutions where {where}", args, cancellationToken: ct);
        return new(rows, page, size, total);
    }
}
