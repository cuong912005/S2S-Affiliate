using System.Data;
using S2S.Contracts.Disputes;
using S2S.Core.Model.Disputes;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Disputes;

public sealed class DisputeRepository(IDbExecutor db)
{
    public IDbExecutor Database => db;
    public Task<DisputeEntity?> GetAsync(Guid id, IDbTransaction? tx = null, bool locked = false, CancellationToken ct = default) =>
        db.QuerySingleAsync<DisputeEntity>("select * from disputes where id=@id" + (locked ? " for update" : ""), new { id }, tx, ct);
    public Task<IReadOnlyList<DisputeEntity>> SearchAsync(Guid actor, string role, DisputeSearchRequest request, CancellationToken ct) =>
        db.QueryAsync<DisputeEntity>("""
            select * from disputes where (@role='Admin' or (@role='Publisher' and publisher_id=@actor)
                or (@role='Advertiser' and advertiser_id=@actor)) and (@status is null or status=@status)
                and (@conversionId is null or conversion_id=@conversionId)
            order by created_at desc,id desc limit @take offset @skip
            """, new { actor, role, request.Status, request.ConversionId, take = request.PageSize, skip = (request.PageIndex-1)*request.PageSize }, cancellationToken: ct);
    // Lọc ghi chú nội bộ tại DB để đối tác không nhận được chúng trong payload trả về.
    public Task<IReadOnlyList<DisputeMessageView>> MessagesAsync(Guid id, bool internalAccess, CancellationToken ct) =>
        db.QueryAsync<DisputeMessageView>("select id,author_id,visibility,body,created_at from dispute_messages where dispute_id=@id and (@internalAccess or visibility='Public') order by created_at,id", new { id, internalAccess }, cancellationToken: ct);
    public Task<IReadOnlyList<DisputeAttachmentView>> AttachmentsAsync(Guid id, bool internalAccess, CancellationToken ct) =>
        db.QueryAsync<DisputeAttachmentView>("select id,visibility,file_name,content_type,size,created_at from dispute_attachments where dispute_id=@id and (@internalAccess or visibility='Public') order by created_at,id", new { id, internalAccess }, cancellationToken: ct);
    public Task<IReadOnlyList<DisputeTransitionView>> TransitionsAsync(Guid id, CancellationToken ct) =>
        db.QueryAsync<DisputeTransitionView>("select from_status,to_status,action,created_at from dispute_transitions where dispute_id=@id order by created_at,id", new { id }, cancellationToken: ct);
}
