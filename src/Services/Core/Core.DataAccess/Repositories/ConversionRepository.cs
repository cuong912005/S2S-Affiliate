using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories;

public sealed class ConversionRepository : BaseRepository<ConversionEntity, Guid>, IConversionRepository
{
    private readonly IDbExecutor _dbExecutor;

    public ConversionRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    public Task<ConversionEntity?> GetByCampaignAndOrderAsync(Guid campaignId, string orderId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from conversions
            where campaign_id = @campaignId
              and order_id = @orderId
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<ConversionEntity>(sql, new { campaignId, orderId }, cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<ConversionEntity>> GetByIdsAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from conversions
            where id = any(@ids)
              and is_deleted = false
            """;

        return _dbExecutor.QueryAsync<ConversionEntity>(sql, new { ids = ids.ToArray() }, cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<ConversionEntity>> GetApprovedUnpaidByPublisherAsync(
        Guid publisherId,
        DateOnly periodFrom,
        DateOnly periodTo,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select c.*
            from conversions c
            where c.publisher_id = @publisherId
              and c.status = @status
              and c.converted_at >= @fromDate
              and c.converted_at < @toDateExclusive
              and c.is_deleted = false
              and not exists (
                  select 1
                  from invoice_lines il
                  where il.conversion_id = c.id
                    and il.is_deleted = false
              )
            order by c.converted_at asc
            """;

        return _dbExecutor.QueryAsync<ConversionEntity>(
            sql,
            new
            {
                publisherId,
                status = ConversionStatus.Approved,
                fromDate = periodFrom.ToDateTime(TimeOnly.MinValue),
                toDateExclusive = periodTo.AddDays(1).ToDateTime(TimeOnly.MinValue)
            },
            cancellationToken: cancellationToken);
    }

    public Task<int> ChangeStatusAsync(
        Guid conversionId,
        ConversionStatus status,
        Guid? reviewedBy,
        string? approvalNote,
        string? rejectionReason,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update conversions
            set status = @status,
                reviewed_by = @reviewedBy,
                reviewed_at = @reviewedAt,
                approval_note = @approvalNote,
                rejection_reason = @rejectionReason,
                updated_at = @reviewedAt,
                updated_by = @reviewedBy
            where id = @conversionId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                conversionId,
                status,
                reviewedBy,
                reviewedAt = DateTime.UtcNow,
                approvalNote,
                rejectionReason
            },
            transaction,
            cancellationToken);
    }

    public Task<int> MarkPaidAsync(IReadOnlyList<Guid> conversionIds, Guid? updatedBy, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update conversions
            set status = @status,
                updated_at = @updatedAt,
                updated_by = @updatedBy
            where id = any(@conversionIds)
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                conversionIds = conversionIds.ToArray(),
                status = ConversionStatus.Paid,
                updatedAt = DateTime.UtcNow,
                updatedBy
            },
            transaction,
            cancellationToken);
    }
}
