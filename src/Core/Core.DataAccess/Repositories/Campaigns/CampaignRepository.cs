using System.Data;
using S2S.Core.Model.Campaigns;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Campaigns;

public sealed class CampaignRepository : BaseRepository<CampaignEntity, Guid>, ICampaignRepository
{
    private readonly IDbExecutor _dbExecutor;

    public CampaignRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<IReadOnlyList<CampaignEntity>> GetActiveByAdvertiserAsync(Guid advertiserId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from vw_core_campaigns
            where advertiser_id = @advertiserId
              and status = @status
              and is_deleted = false
            order by start_date desc
            """;

        return _dbExecutor.QueryAsync<CampaignEntity>(
            sql,
            new { advertiserId, status = CampaignStatus.Active },
            cancellationToken: cancellationToken);
    }

    // Danh mục chỉ công khai chiến dịch hợp lệ; bộ lọc client không được nới điều kiện này.
    public async Task<S2S.SharedKernel.Results.PagedResult<CampaignEntity>> GetPublisherCatalogAsync(
        S2S.SharedKernel.Filtering.QueryFilter filter, CancellationToken cancellationToken = default)
    {
        // Danh mục có phạm vi công khai cố định. Bộ lọc của bên gọi chỉ có thể thu hẹp phạm vi đó.
        const string predicate = """
            from vw_core_campaigns
            where is_deleted = false and status = @status
              and start_date <= @today and (end_date is null or end_date >= @today)
              and (@search is null or name ilike @search or campaign_code ilike @search)
            """;
        var page = Math.Max(1, filter.PageIndex);
        var size = Math.Clamp(filter.PageSize, 1, 200);
        var parameters = new { status = CampaignStatus.Active, today = DateOnly.FromDateTime(DateTime.UtcNow),
            search = string.IsNullOrWhiteSpace(filter.Search) ? null : $"%{filter.Search.Trim()}%", limit = size, offset = (page - 1) * size };
        var rows = await _dbExecutor.QueryAsync<CampaignEntity>("select * " + predicate + " order by name, id limit @limit offset @offset", parameters, cancellationToken: cancellationToken);
        var total = await _dbExecutor.QuerySingleAsync<long>("select count(*) " + predicate, parameters, cancellationToken: cancellationToken);
        return new(rows, page, size, total);
    }

    // Tra các chiến dịch thuộc nhà quảng cáo được yêu cầu.
    public Task<IReadOnlyList<CampaignEntity>> GetByAdvertiserAsync(Guid advertiserId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from vw_core_campaigns
            where advertiser_id = @advertiserId
              and is_deleted = false
            order by start_date desc
            """;
        return _dbExecutor.QueryAsync<CampaignEntity>(sql, new { advertiserId }, cancellationToken: cancellationToken);
    }

    // Tra chiến dịch theo mã gửi kèm postback.
    public Task<CampaignEntity?> GetByCampaignCodeAsync(string campaignCode, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from vw_core_campaigns
            where campaign_code = @campaignCode
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<CampaignEntity>(sql, new { campaignCode }, cancellationToken: cancellationToken);
    }

    public Task<int> ChangeStatusAsync(Guid campaignId, CampaignStatus status, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update campaigns
            set status = @status,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @campaignId
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { campaignId, status, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> UpdateCommissionAsync(
        Guid campaignId,
        CommissionType commissionType,
        decimal commissionValue,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update campaigns
            set commission_type = @commissionType,
                commission_value = @commissionValue,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @campaignId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { campaignId, commissionType, commissionValue, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }

    public Task<int> UpdatePostbackCredentialAsync(
        Guid campaignId,
        string apiKeyHash,
        string secret,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update campaigns
            set postback_api_key_hash = @apiKeyHash,
                postback_secret = @secret,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @campaignId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { campaignId, apiKeyHash, secret, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }
}
