using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using System.Data;

namespace S2S.Core.DataAccess.Repositories.Conversions;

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
            from vw_core_conversions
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
            from vw_core_conversions
            where id = any(@ids)
              and is_deleted = false
            """;

        return _dbExecutor.QueryAsync<ConversionEntity>(sql, new { ids = ids.ToArray() }, cancellationToken: cancellationToken);
    }

    // Khóa theo chiến dịch và mã đơn trước khi kiểm tra trùng lặp.
    public async Task<ConversionEntity?> GetByCampaignAndOrderForUpdateAsync(
        Guid campaignId, string orderId, IDbTransaction transaction, CancellationToken cancellationToken = default)
    {
        // Lấy khóa theo khóa nghiệp vụ ngay cả khi bản ghi đầu tiên chưa tồn tại. Postback thứ hai
        // chờ giao dịch đầu commit rồi đọc kết quả ở mức ReadCommitted.
        await _dbExecutor.ExecuteCommandAsync(
            "select pg_advisory_xact_lock(hashtextextended(@lockKey, 0))",
            new { lockKey = $"postback:{campaignId:D}:{orderId}" }, transaction, cancellationToken);
        return await _dbExecutor.QuerySingleAsync<ConversionEntity>(
            "select * from conversions where campaign_id = @campaignId and order_id = @orderId and not is_deleted for update",
            new { campaignId, orderId }, transaction, cancellationToken);
    }

    // Khóa các đơn đủ điều kiện khi lập hóa đơn để cùng khoản hoa hồng không bị lấy hai lần.
    public Task<IReadOnlyList<ConversionEntity>> GetApprovedUnpaidByPublisherAsync(
        Guid publisherId,
        DateOnly periodFrom,
        DateOnly periodTo,
        string currency,
        IDbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select c.*
            from conversions c
            where c.publisher_id = @publisherId
              and c.status in (@status, @partiallyRefunded)
              and c.commission_amount > 0
              and c.currency = @currency
              and c.converted_at >= @fromDate
              and c.converted_at < @toDateExclusive
              and c.is_deleted = false
              and not exists (select 1 from invoice_lines il join invoices i on i.id = il.invoice_id
                  where il.conversion_id = c.id and not il.is_deleted and not i.is_deleted and i.status <> 4)
            order by c.id
            for update of c
            """;

        return _dbExecutor.QueryAsync<ConversionEntity>(
            sql,
            new
            {
                publisherId,
                status = ConversionStatus.Approved,
                partiallyRefunded = ConversionStatus.PartiallyRefunded,
                currency,
                fromDate = periodFrom.ToDateTime(TimeOnly.MinValue),
                toDateExclusive = periodTo.AddDays(1).ToDateTime(TimeOnly.MinValue)
            },
            transaction, cancellationToken);
    }

    // Khóa theo thứ tự mã cố định để các batch giao nhau giảm nguy cơ deadlock.
    public Task<IReadOnlyList<ConversionEntity>> GetForUpdateAsync(IReadOnlyList<Guid> ids, IDbTransaction transaction, CancellationToken cancellationToken = default) =>
        _dbExecutor.QueryAsync<ConversionEntity>("select * from conversions where id = any(@ids) and not is_deleted order by id for update", new { ids = ids.ToArray() }, transaction, cancellationToken);

    // Kiểm tra xem chuyển đổi có thuộc hóa đơn còn hiệu lực hay không.
    public async Task<bool> IsInvoicedAsync(Guid id, IDbTransaction transaction, CancellationToken cancellationToken = default) =>
        await _dbExecutor.QuerySingleAsync<bool>("""
            select exists(select 1 from invoice_lines il join invoices i on i.id = il.invoice_id
                where il.conversion_id = @id and not il.is_deleted and not i.is_deleted and i.status <> 4)
            """, new { id }, transaction, cancellationToken);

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
                updated_by = @reviewedBy,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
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

    // Chuyển các đơn đủ trạng thái sang đã thanh toán.
    public Task<int> MarkPaidAsync(IReadOnlyList<Guid> conversionIds, Guid? updatedBy, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update conversions
            set status = @status,
                updated_at = @updatedAt,
                updated_by = @updatedBy,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = any(@conversionIds) and not is_deleted and status in (2, 8)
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
