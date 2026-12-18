using System.Data;
using Microsoft.Extensions.DependencyInjection;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Participation;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories.Participation;

public sealed class CampaignApplicationRepository(IDbExecutor db) : BaseRepository<CampaignApplicationEntity, Guid>(db);
public sealed class CampaignMembershipRepository(IDbExecutor db) : BaseRepository<CampaignMembershipEntity, Guid>(db);

public sealed class CampaignParticipationRepository(IDbExecutor db)
{
    // Đọc chiến dịch và lấy khóa SQL theo chế độ giao dịch khi cần.
    public Task<CampaignEntity?> CampaignAsync(Guid id, IDbTransaction? tx, bool exclusive, CancellationToken ct) =>
        db.QuerySingleAsync<CampaignEntity>("select * from campaigns where id=@id and is_deleted=false" + (tx is null ? "" : exclusive ? " for update" : " for share"), new { id }, tx, ct);

    // Khóa cặp chiến dịch và Publisher ngay cả khi chưa có membership để chống tham gia trùng.
    public Task LockPairAsync(Guid campaignId, Guid publisherId, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@key,0))", new { key = $"campaign-membership:{campaignId:D}:{publisherId:D}" }, tx, ct);

    public Task LockCommandAsync(Guid actorId, string key, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("select pg_advisory_xact_lock(hashtextextended(@key,0))", new { key = $"campaign-command:{actorId:D}:{key}" }, tx, ct);

    // Đọc đơn tham gia theo mã đơn từ dữ liệu chưa xóa.
    public Task<CampaignApplicationEntity?> ApplicationAsync(Guid id, IDbTransaction? tx, CancellationToken ct) =>
        db.QuerySingleAsync<CampaignApplicationEntity>("select * from campaign_applications where id=@id and is_deleted=false", new { id }, tx, ct);

    public Task<CampaignApplicationEntity?> LatestApplicationAsync(Guid campaignId, Guid publisherId, IDbTransaction? tx, CancellationToken ct) =>
        db.QuerySingleAsync<CampaignApplicationEntity>("select * from campaign_applications where campaign_id=@campaignId and publisher_id=@publisherId and is_deleted=false order by submitted_at desc,id desc limit 1", new { campaignId, publisherId }, tx, ct);

    // Đọc tư cách tham gia theo cặp chiến dịch và nhà xuất bản.
    public Task<CampaignMembershipEntity?> MembershipAsync(Guid campaignId, Guid publisherId, IDbTransaction? tx, CancellationToken ct) =>
        db.QuerySingleAsync<CampaignMembershipEntity>("select * from campaign_memberships where campaign_id=@campaignId and publisher_id=@publisherId and is_deleted=false", new { campaignId, publisherId }, tx, ct);

    public Task<CampaignMembershipEntity?> MembershipByIdAsync(Guid id, CancellationToken ct) =>
        db.QuerySingleAsync<CampaignMembershipEntity>("select * from campaign_memberships where id=@id and is_deleted=false", new { id }, cancellationToken: ct);

    // Đọc nội dung điều khoản theo chiến dịch và số phiên bản.
    public Task<string?> TermsAsync(Guid campaignId, int version, IDbTransaction? tx, CancellationToken ct) =>
        db.QuerySingleAsync<string>("select content from campaign_terms where campaign_id=@campaignId and version=@version", new { campaignId, version }, tx, ct);

    // Thêm nội dung điều khoản cho một phiên bản mới.
    public Task AddTermsAsync(Guid campaignId, int version, string content, Guid actor, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("insert into campaign_terms(campaign_id,version,content,created_by) values(@campaignId,@version,@content,@actor)", new { campaignId, version, content, actor }, tx, ct);

    // Ghi chế độ tham gia và phiên bản điều khoản của chiến dịch.
    public async Task ConfigureAsync(CampaignEntity campaign, Guid actor, IDbTransaction tx, CancellationToken ct)
    {
        campaign.RowVersion = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        await db.ExecuteCommandAsync("update campaigns set participation_mode=@ParticipationMode,terms_version=@TermsVersion,row_version=@RowVersion,updated_at=now(),updated_by=@actor where id=@Id",
            new { campaign.Id, campaign.ParticipationMode, campaign.TermsVersion, campaign.RowVersion, actor }, tx, ct);
    }

    public Task<ParticipationCommandRecord?> CommandAsync(Guid actor, string key, IDbTransaction tx, CancellationToken ct) =>
        db.QuerySingleAsync<ParticipationCommandRecord>("select request_hash,response_json::text from campaign_participation_commands where actor_id=@actor and idempotency_key=@key", new { actor, key }, tx, ct);

    public Task SaveCommandAsync(Guid actor, string key, string hash, string response, IDbTransaction tx, CancellationToken ct) =>
        db.ExecuteCommandAsync("insert into campaign_participation_commands(actor_id,idempotency_key,request_hash,response_json) values(@actor,@key,@hash,cast(@response as jsonb))", new { actor, key, hash, response }, tx, ct);

    // Lấy dữ liệu phân trang các đơn tham gia.
    public Task<PagedResult<CampaignApplicationEntity>> SearchApplicationsAsync(Guid? campaignId, Guid? publisherId, Guid? advertiserId, int? status, int page, int size, CancellationToken ct) =>
        SearchAsync<CampaignApplicationEntity>("campaign_applications", campaignId, publisherId, advertiserId, status, page, size, ct);

    // Lấy dữ liệu phân trang các đối tác chiến dịch.
    public Task<PagedResult<CampaignMembershipEntity>> SearchMembershipsAsync(Guid? campaignId, Guid? publisherId, Guid? advertiserId, int? status, int page, int size, CancellationToken ct) =>
        SearchAsync<CampaignMembershipEntity>("campaign_memberships", campaignId, publisherId, advertiserId, status, page, size, ct);

    private async Task<PagedResult<T>> SearchAsync<T>(string table, Guid? campaignId, Guid? publisherId, Guid? advertiserId, int? status, int page, int size, CancellationToken ct)
    {
        // Tên bảng do hai bên gọi nội bộ chọn và không lấy từ dữ liệu yêu cầu.
        var predicate = $"from {table} p join campaigns c on c.id=p.campaign_id where p.is_deleted=false and c.is_deleted=false and (cast(@campaignId as uuid) is null or p.campaign_id=@campaignId) and (cast(@publisherId as uuid) is null or p.publisher_id=@publisherId) and (cast(@advertiserId as uuid) is null or c.advertiser_id=@advertiserId) and (cast(@status as integer) is null or p.status=@status)";
        var args = new { campaignId, publisherId, advertiserId, status, size, offset = (long)(page - 1) * size };
        var rows = await db.QueryAsync<T>("select p.* " + predicate + " order by p.created_at desc,p.id limit @size offset @offset", args, cancellationToken: ct);
        var count = await db.QuerySingleAsync<long>("select count(*) " + predicate, args, cancellationToken: ct);
        return new(rows, page, size, count);
    }
}

public sealed class ParticipationCommandRecord
{
    public string RequestHash { get; set; } = "";
    public string ResponseJson { get; set; } = "";
}

public static class CampaignParticipationDataAccessExtensions
{
    public static IServiceCollection AddCampaignParticipationDataAccess(this IServiceCollection services)
    {
        services.AddScoped<CampaignParticipationRepository>();
        services.AddScoped<CampaignApplicationRepository>();
        services.AddScoped<CampaignMembershipRepository>();
        return services;
    }
}
