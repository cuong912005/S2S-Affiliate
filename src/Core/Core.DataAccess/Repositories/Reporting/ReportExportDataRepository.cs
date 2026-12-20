using System.Data;
using S2S.Contracts.Reports;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class ReportExportDataRow
{
    public RevenueGridRow? GridRow { get; set; }
    public string RowKind { get; set; } = "";
    public Guid? CampaignId { get; set; }
    public Guid? PublisherId { get; set; }
    public Guid? ProductId { get; set; }
    public string? Sku { get; set; }
    public string? ProductName { get; set; }
    public string? Category { get; set; }
    public string Currency { get; set; } = "";
    public long Clicks { get; set; }
    public long Conversions { get; set; }
    public decimal Revenue { get; set; }
    public decimal Commission { get; set; }
    public long UnitsSold { get; set; }
    public decimal GrossRevenue { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetRevenue { get; set; }
}

public sealed class ReportExportDataRepository(IDbExecutor db, RevenueGridRepository grid, IUnitOfWorkFactory unitOfWorkFactory)
{
    public Task<IUnitOfWork> OpenSnapshotAsync(CancellationToken ct)
        => unitOfWorkFactory.BeginAsync(IsolationLevel.RepeatableRead, ct);

    // Dùng mốc asOf của tác vụ cho mọi trang để giới hạn dữ liệu theo cùng thời điểm xuất.
    public async Task<IReadOnlyList<ReportExportDataRow>> PageAsync(ExportReportRequest request, DateTime asOf, int offset,
        IDbTransaction transaction, CancellationToken ct)
    {
        if (request.Grid is not null)
        {
            var rows = await grid.PageAsync(request.Grid with { Range = request.Range }, offset, 1000, asOf, transaction, ct);
            return rows.Select(row => new ReportExportDataRow { GridRow = row }).ToArray();
        }
        var campaign = request.ReportType == "advertiser:campaign-performance";
        var products = request.ReportType == "advertiser:products";
        var categories = request.ReportType == "advertiser:product-categories";
        var parameters = new { from = request.Range.FromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            until = request.Range.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), asOf, offset,
            request.Range.CampaignId, request.Range.PublisherId, request.Range.AdvertiserId,
            request.Range.ProductId, request.Range.ProductCategory };
        string sql;
        if (products || categories)
        {
            var productFields = products ? "ci.product_id, ci.sku, ci.product_name, ci.category" : "null::uuid as product_id,null::text as sku,null::text as product_name,coalesce(ci.category,'Chua phan loai') as category";
            var grouping = products ? "ci.product_id,ci.sku,ci.product_name,ci.category,ci.currency" : "coalesce(ci.category,'Chua phan loai'),ci.currency";
            sql = $"""
                select 'merchandise' as row_kind,{productFields},ci.currency,count(distinct ci.conversion_id) as conversions,
                  coalesce(sum(ci.quantity),0)::bigint as units_sold,coalesce(sum(ci.quantity*ci.unit_price),0) as gross_revenue,
                  coalesce(sum(ci.discount_amount),0) as discount_amount,coalesce(sum(ci.line_amount),0) as net_revenue
                from vw_report_conversion_items ci
                where ci.converted_at>=@from and ci.converted_at<@until and ci.order_created_at<=@asOf and ci.created_at<=@asOf
                  and ci.conversion_status in (2,8,5)
                  and (@campaignId is null or ci.campaign_id=@campaignId) and (@publisherId is null or ci.publisher_id=@publisherId)
                  and (@advertiserId is null or ci.advertiser_id=@advertiserId) and (@productId is null or ci.product_id=@productId)
                  and (@productCategory is null or ci.category=@productCategory)
                group by {grouping}
                order by currency,category,product_name,sku,product_id offset @offset limit 1000
                """;
        }
        else
        {
            var campaignSelect = campaign ? "cv.campaign_id" : "null::uuid";
            var clickCampaignSelect = campaign ? "c.campaign_id" : "null::uuid";
            var groupCampaign = campaign ? ",cv.campaign_id" : "";
            var clickGroup = campaign ? "group by c.campaign_id" : "";
            sql = $"""
                select * from (
                  select 'financial' as row_kind,{campaignSelect} as campaign_id,cv.currency,0::bigint as clicks,count(*) as conversions,
                    coalesce(sum(case when cv.conversion_status in (2,8,5) then cv.order_amount else 0 end),0) as revenue,
                    coalesce(sum(case when cv.conversion_status in (2,8,5) then cv.commission_amount else 0 end),0) as commission
                  from vw_report_conversions cv
                  where cv.converted_at>=@from and cv.converted_at<@until and cv.created_at<=@asOf
                    and (@campaignId is null or cv.campaign_id=@campaignId) and (@publisherId is null or cv.publisher_id=@publisherId)
                    and (@advertiserId is null or cv.advertiser_id=@advertiserId)
                  group by cv.currency{groupCampaign}
                  union all
                  select 'traffic',{clickCampaignSelect},''::text,count(*),0::bigint,0::numeric,0::numeric
                  from vw_report_clicks c
                  where c.clicked_at>=@from and c.clicked_at<@until and c.created_at<=@asOf
                    and (@campaignId is null or c.campaign_id=@campaignId) and (@publisherId is null or c.publisher_id=@publisherId)
                    and (@advertiserId is null or c.advertiser_id=@advertiserId)
                  {clickGroup}
                ) report_rows order by row_kind,currency,campaign_id offset @offset limit 1000
                """;
        }
        return await db.QueryAsync<ReportExportDataRow>(sql, parameters, transaction, ct);
    }
}
