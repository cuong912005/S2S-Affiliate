using System.Data;
using S2S.Contracts.Reports;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class RevenueGridRepository(IDbExecutor db, IUnitOfWorkFactory unitOfWorkFactory)
{
    private const string Filtered = """
        with filtered as (
            select * from vw_report_revenue_lines
            where converted_at >= @fromDate and converted_at < @until
              and (cast(@asOf as timestamptz) is null or created_at <= @asOf)
              and (cast(@campaignId as uuid) is null or campaign_id = @campaignId)
              and (cast(@advertiserId as uuid) is null or advertiser_id = @advertiserId)
              and (cast(@publisherId as uuid) is null or publisher_id = @publisherId)
              and (not @withoutPublisher or publisher_id is null)
              and (cast(@conversionId as uuid) is null or conversion_id = @conversionId)
              and (cast(@productId as uuid) is null or product_id = @productId)
              and (cast(@productCategory as text) is null or category = @productCategory)
              and (cast(@productKey as text) is null or product_key = @productKey)
              and (cast(@currency as text) is null or currency = @currency)
              and (cast(@status as integer) is null or conversion_status = @status)
              and (cast(@campaign as text) is null or strpos(lower(concat_ws(' ', campaign_code, campaign_name, campaign_id)), lower(@campaign)) > 0)
              and (cast(@advertiser as text) is null or strpos(lower(concat_ws(' ', advertiser_name, advertiser_id)), lower(@advertiser)) > 0)
              and (cast(@publisher as text) is null or strpos(lower(concat_ws(' ', publisher_name, publisher_id)), lower(@publisher)) > 0)
              and (cast(@order as text) is null or strpos(lower(order_id), lower(@order)) > 0)
              and (cast(@product as text) is null or strpos(lower(concat_ws(' ', sku, product_name, category)), lower(@product)) > 0)
        )
        """;

    private const string Aggregates = """
        count(distinct conversion_id) as orders,
        count(distinct conversion_id) filter (where conversion_status in (2,5,8)) as recognized_orders,
        sum(quantity)::bigint as quantity, sum(order_amount) as order_amount,
        sum(refunded_amount) as refunded_amount, sum(revenue) as revenue, sum(commission) as commission
        """;

    private const string OrderColumns = """
        conversion_id, order_id, converted_at, conversion_status, campaign_id, campaign_code, campaign_name,
        advertiser_id, advertiser_name, publisher_id, publisher_name
        """;

    private static (string Key, string Fields, string Group) Grouping(string groupBy) => groupBy switch
    {
        "campaign" => ("campaign_id::text", "campaign_id, campaign_code, campaign_name, advertiser_id, advertiser_name",
            "campaign_id, campaign_code, campaign_name, advertiser_id, advertiser_name"),
        "publisher" => ("coalesce(publisher_id::text, 'none')", "publisher_id, publisher_name", "publisher_id, publisher_name"),
        "advertiser" => ("advertiser_id::text", "advertiser_id, advertiser_name", "advertiser_id, advertiser_name"),
        "campaign-publisher" => ("campaign_id::text || ':' || coalesce(publisher_id::text, 'none')",
            "campaign_id, campaign_code, campaign_name, publisher_id, publisher_name, advertiser_id, advertiser_name",
            "campaign_id, campaign_code, campaign_name, publisher_id, publisher_name, advertiser_id, advertiser_name"),
        "order" => ("conversion_id::text", OrderColumns, OrderColumns),
        "product" => ("product_key", "product_key, product_id, max(sku) as sku, max(product_name) as product_name, max(category) as category",
            "product_key, product_id"),
        _ => throw new ArgumentException("Unsupported revenue report group", nameof(groupBy))
    };

    private static string RowsSql(string groupBy)
    {
        if (groupBy == "line")
            return """
                select conversion_id::text || ':' || line_id::text || ':' || is_placeholder::text as key,
                    conversion_id, order_id, converted_at, conversion_status, campaign_id, campaign_code, campaign_name,
                    advertiser_id, advertiser_name, publisher_id, publisher_name, line_id, is_placeholder,
                    product_key, product_id, sku, product_name, category, item_currency, unit_price, discount_amount,
                    line_amount, currency, 1::bigint as orders,
                    case when conversion_status in (2,5,8) then 1::bigint else 0::bigint end as recognized_orders,
                    quantity::bigint, order_amount, refunded_amount, revenue, commission
                from filtered
                """;
        var grouping = Grouping(groupBy);
        return $"""
            select ({grouping.Key}) || ':' || currency as key, {grouping.Fields}, currency, {Aggregates}
            from filtered group by {grouping.Group}, currency
            """;
    }

    private static string Sort(RevenueGridRequest request)
    {
        var column = request.SortBy switch
        {
            "orders" => "orders", "recognizedOrders" => "recognized_orders", "quantity" => "quantity",
            "orderAmount" => "order_amount", "refundedAmount" => "refunded_amount", "commission" => "commission",
            "currency" => "currency",
            "campaign" when request.GroupBy is "campaign" or "campaign-publisher" or "order" or "line" => "campaign_name",
            "publisher" when request.GroupBy is "publisher" or "campaign-publisher" or "order" or "line" => "publisher_name",
            "advertiser" when request.GroupBy is "advertiser" or "campaign" or "campaign-publisher" or "order" or "line" => "advertiser_name",
            "product" when request.GroupBy is "product" or "line" => "product_name",
            "order" when request.GroupBy is "order" or "line" => "order_id",
            "date" when request.GroupBy is "order" or "line" => "converted_at",
            _ => "revenue"
        };
        return $"{column} {(request.Descending ? "desc" : "asc")} nulls last, key";
    }

    private static object Parameters(RevenueGridRequest request, long offset, int limit, DateTime? asOf) => new
    {
        fromDate = request.Range.FromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        until = request.Range.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        request.Range.CampaignId, request.Range.AdvertiserId, request.Range.PublisherId,
        request.Range.ProductId, request.Range.ProductCategory,
        request.Campaign, request.Publisher, request.Advertiser, request.Order, request.Product,
        request.Currency, request.Status, request.ConversionId, request.ProductKey, request.WithoutPublisher,
        offset, limit, asOf
    };

    public Task<IReadOnlyList<RevenueGridRow>> PageAsync(RevenueGridRequest request, long offset, int limit,
        DateTime? asOf, IDbTransaction transaction, CancellationToken ct)
    {
        var sql = $"{Filtered} {RowsSql(request.GroupBy)} order by {Sort(request)} offset @offset limit @limit";
        return db.QueryAsync<RevenueGridRow>(sql, Parameters(request, offset, limit, asOf), transaction, ct);
    }

    public async Task<RevenueGridView> GetAsync(RevenueGridRequest request, CancellationToken ct)
    {
        await using var snapshot = await unitOfWorkFactory.BeginAsync(IsolationLevel.RepeatableRead, ct);
        var items = await PageAsync(request, (long)(request.PageIndex - 1) * request.PageSize, request.PageSize,
            null, snapshot.Transaction, ct);
        var rowsSql = RowsSql(request.GroupBy);
        var sql = $"""
            {Filtered}, grouped as ({rowsSql}), row_counts as (
                select currency, count(*) as rows from grouped group by currency
            ), totals as (
                select currency, {Aggregates}, max(projected_at) as projected_at
                from filtered group by currency
            )
            select t.*, c.rows from totals t join row_counts c using (currency) order by currency
            """;
        var totals = await db.QueryAsync<RevenueGridTotal>(sql, Parameters(request, 0, 0, null), snapshot.Transaction, ct);
        await snapshot.CommitAsync(ct);
        return new RevenueGridView(items, totals.Sum(t => t.Rows), totals,
            totals.Count == 0 ? null : totals.Max(t => t.ProjectedAt));
    }
}
