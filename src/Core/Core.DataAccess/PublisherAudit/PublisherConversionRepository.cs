using Microsoft.Extensions.DependencyInjection;
using S2S.Contracts.PublisherConversions;
using S2S.Core.DataAccess.Mapping;
using S2S.Core.DataAccess.Query;
using S2S.Core.Model.PublisherConversions;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.PublisherAudit;

public interface IPublisherConversionRepository
{
    Task<PagedResult<PublisherConversionReadEntity>> SearchAsync(QueryFilter scopedFilter, CancellationToken cancellationToken);
    Task<PublisherConversionReadEntity?> GetAsync(Guid id, Guid publisherId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PublisherConversionHistoryView>> GetHistoryAsync(Guid id, Guid publisherId, CancellationToken cancellationToken);
}

public sealed class PublisherConversionRepository(IDbExecutor db) : IPublisherConversionRepository
{
    // Lấy dữ liệu phân trang chuyển đổi của nhà xuất bản.
    public async Task<PagedResult<PublisherConversionReadEntity>> SearchAsync(QueryFilter scopedFilter, CancellationToken cancellationToken)
    {
        var builder = new SqlQueryBuilder(EntityMap.Create<PublisherConversionReadEntity>());
        var select = builder.BuildSelect(scopedFilter);
        var count = builder.BuildCount(scopedFilter);
        var items = await db.QueryAsync<PublisherConversionReadEntity>(select.Sql, select.Parameters, cancellationToken: cancellationToken);
        var total = await db.QuerySingleAsync<long>(count.Sql, count.Parameters, cancellationToken: cancellationToken);
        return new(items, scopedFilter.PageIndex, scopedFilter.PageSize, total);
    }

    // Đọc đơn từ view và ràng buộc theo mã nhà xuất bản.
    public Task<PublisherConversionReadEntity?> GetAsync(Guid id, Guid publisherId, CancellationToken cancellationToken) =>
        db.QuerySingleAsync<PublisherConversionReadEntity>("select * from vw_publisher_conversions where id = @id and publisher_id = @publisherId and not is_deleted",
            new { id, publisherId }, cancellationToken: cancellationToken);

    // Ràng buộc Publisher ngay trong truy vấn lịch sử để mã đơn không mở quyền đọc chéo.
    public Task<IReadOnlyList<PublisherConversionHistoryView>> GetHistoryAsync(Guid id, Guid publisherId, CancellationToken cancellationToken) =>
        db.QueryAsync<PublisherConversionHistoryView>("""
            select h.id, h.occurred_at, h.status, h.order_amount, h.commission_amount, h.currency,
                h.public_reason_code, h.invoice_id, h.is_legacy_snapshot
            from conversion_public_history h
            join conversions c on c.id = h.conversion_id
            where c.id = @id and c.publisher_id = @publisherId and not c.is_deleted
            order by h.id desc limit 501
            """, new { id, publisherId }, cancellationToken: cancellationToken);
}

public static class PublisherAuditDataAccessExtensions
{
    public static IServiceCollection AddPublisherAuditDataAccess(this IServiceCollection services) =>
        services.AddScoped<IPublisherConversionRepository, PublisherConversionRepository>();
}
