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
                updated_at = @updatedAt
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
                updated_at = @updatedAt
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
                updated_at = @updatedAt
            where id = @campaignId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { campaignId, apiKeyHash, secret, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }
}
