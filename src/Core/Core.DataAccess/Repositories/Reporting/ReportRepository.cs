using S2S.Contracts.Reports;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Reporting;

public sealed class ReportRepository(IDbExecutor dbExecutor) : IReportRepository
{
    // Tính các chỉ số trong kỳ từ các view báo cáo.
    public async Task<ReportMetricView> GetMetricAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                (select count(1)
                 from vw_report_clicks c
                 where c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@campaignId is null or c.campaign_id = @campaignId)
                   and (@publisherId is null or c.publisher_id = @publisherId)
                   and (@advertiserId is null or c.advertiser_id = @advertiserId)) as clicks,
                (select count(1)
                 from vw_report_conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and (@advertiserId is null or cv.advertiser_id = @advertiserId)) as conversions,
                (select coalesce(sum(cv.order_amount), 0)
                 from vw_report_conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and (@advertiserId is null or cv.advertiser_id = @advertiserId)
                   and cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as revenue,
                (select coalesce(sum(cv.commission_amount), 0)
                 from vw_report_conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and (@advertiserId is null or cv.advertiser_id = @advertiserId)
                   and cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as commission,
                (select count(1)
                 from vw_report_conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and (@advertiserId is null or cv.advertiser_id = @advertiserId)
                   and cv.conversion_status = @fraudStatus) as suspiciousCount,
                (select coalesce(sum(ci.quantity), 0)
                 from vw_report_conversion_items ci
                 where ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@publisherId is null or ci.publisher_id = @publisherId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)
                   and (@productId is null or ci.product_id = @productId)
                   and (@productCategory is null or ci.category = @productCategory)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as unitsSold,
                (select coalesce(sum(ci.line_amount), 0)
                 from vw_report_conversion_items ci
                 where ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@publisherId is null or ci.publisher_id = @publisherId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)
                   and (@productId is null or ci.product_id = @productId)
                   and (@productCategory is null or ci.category = @productCategory)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as productRevenue,
                (select count(distinct ci.product_key)
                 from vw_report_conversion_items ci
                 where ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@publisherId is null or ci.publisher_id = @publisherId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)
                   and (@productId is null or ci.product_id = @productId)
                   and (@productCategory is null or ci.category = @productCategory)
                  ) as uniqueProducts
            """;

        var row = await dbExecutor.QuerySingleAsync<MetricRow>(sql, BuildParameters(request), cancellationToken: cancellationToken)
            ?? new MetricRow();
        var rate = row.Clicks <= 0 ? 0 : Math.Round((decimal)row.Conversions / row.Clicks * 100, 2);
        return new ReportMetricView(row.Clicks, row.Conversions, rate, row.Revenue, row.Commission,
            row.SuspiciousCount, row.UnitsSold, row.ProductRevenue, row.UniqueProducts);
    }

    // Nhóm và tính số liệu theo chiến dịch.
    public Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                cv.campaign_id as campaignId,
                null::uuid as publisherId,
                (select count(1)
                 from vw_report_clicks c
                 where c.campaign_id = cv.campaign_id
                   and c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@publisherId is null or c.publisher_id = @publisherId)) as clicks,
                count(1) as conversions,
                coalesce(sum(case when cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus) then cv.order_amount else 0 end), 0) as revenue,
                coalesce(sum(case when cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus) then cv.commission_amount else 0 end), 0) as commission,
                (select coalesce(sum(ci.quantity), 0)
                 from vw_report_conversion_items ci
                 where ci.campaign_id = cv.campaign_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@publisherId is null or ci.publisher_id = @publisherId)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as unitsSold,
                (select coalesce(sum(ci.line_amount), 0)
                 from vw_report_conversion_items ci
                 where ci.campaign_id = cv.campaign_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@publisherId is null or ci.publisher_id = @publisherId)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as productRevenue,
                (select count(distinct ci.product_key)
                 from vw_report_conversion_items ci
                 where ci.campaign_id = cv.campaign_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@publisherId is null or ci.publisher_id = @publisherId)) as uniqueProducts
            from vw_report_conversions cv
            where cv.converted_at >= @fromDate
              and cv.converted_at < @toDateExclusive
              and (@campaignId is null or cv.campaign_id = @campaignId)
              and (@publisherId is null or cv.publisher_id = @publisherId)
              and (@advertiserId is null or cv.advertiser_id = @advertiserId)
            group by cv.campaign_id
            order by revenue desc
            """;

        return dbExecutor.QueryAsync<ReportBreakdownView>(sql, BuildParameters(request), cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<ReportBreakdownView>> GetPublisherBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                null::uuid as campaignId,
                cv.publisher_id as publisherId,
                (select count(1)
                 from vw_report_clicks c
                 where c.publisher_id = cv.publisher_id
                   and c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@campaignId is null or c.campaign_id = @campaignId)
                   and (@advertiserId is null or c.advertiser_id = @advertiserId)) as clicks,
                count(1) as conversions,
                coalesce(sum(case when cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus) then cv.order_amount else 0 end), 0) as revenue,
                coalesce(sum(case when cv.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus) then cv.commission_amount else 0 end), 0) as commission,
                (select coalesce(sum(ci.quantity), 0)
                 from vw_report_conversion_items ci
                 where ci.publisher_id = cv.publisher_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as unitsSold,
                (select coalesce(sum(ci.line_amount), 0)
                 from vw_report_conversion_items ci
                 where ci.publisher_id = cv.publisher_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)
                   and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)) as productRevenue,
                (select count(distinct ci.product_key)
                 from vw_report_conversion_items ci
                 where ci.publisher_id = cv.publisher_id
                   and ci.converted_at >= @fromDate and ci.converted_at < @toDateExclusive
                   and (@campaignId is null or ci.campaign_id = @campaignId)
                   and (@advertiserId is null or ci.advertiser_id = @advertiserId)) as uniqueProducts
            from vw_report_conversions cv
            where cv.converted_at >= @fromDate
              and cv.converted_at < @toDateExclusive
              and (@campaignId is null or cv.campaign_id = @campaignId)
              and (@publisherId is null or cv.publisher_id = @publisherId)
              and (@advertiserId is null or cv.advertiser_id = @advertiserId)
              and cv.publisher_id is not null
            group by cv.publisher_id
            order by commission desc
            """;

        return dbExecutor.QueryAsync<ReportBreakdownView>(sql, BuildParameters(request), cancellationToken: cancellationToken);
    }

    // Nhóm dòng chuyển đổi theo sản phẩm và tiền tệ.
    public Task<IReadOnlyList<ProductPerformanceView>> GetProductPerformanceAsync(
        ReportRangeRequest request,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                ci.product_id as productId,
                ci.sku,
                ci.product_name as productName,
                ci.category,
                ci.currency,
                count(distinct ci.conversion_id) as conversions,
                coalesce(sum(ci.quantity), 0) as unitsSold,
                coalesce(sum(ci.quantity * ci.unit_price), 0) as grossRevenue,
                coalesce(sum(ci.discount_amount), 0) as discountAmount,
                coalesce(sum(ci.line_amount), 0) as netRevenue,
                coalesce(sum(ci.quantity * ci.unit_price) / nullif(sum(ci.quantity), 0), 0) as averageUnitPrice
            from vw_report_conversion_items ci
            where ci.converted_at >= @fromDate
              and ci.converted_at < @toDateExclusive
              and (@campaignId is null or ci.campaign_id = @campaignId)
              and (@publisherId is null or ci.publisher_id = @publisherId)
              and (@advertiserId is null or ci.advertiser_id = @advertiserId)
              and (@productId is null or ci.product_id = @productId)
              and (@productCategory is null or ci.category = @productCategory)
              and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)
            group by ci.product_id, ci.sku, ci.product_name, ci.category, ci.currency
            order by netRevenue desc, unitsSold desc
            """;

        return dbExecutor.QueryAsync<ProductPerformanceView>(sql, BuildParameters(request), cancellationToken: cancellationToken);
    }

    // Nhóm dòng chuyển đổi theo danh mục và tiền tệ.
    public Task<IReadOnlyList<ProductCategoryPerformanceView>> GetProductCategoryPerformanceAsync(
        ReportRangeRequest request,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                coalesce(ci.category, 'Chua phan loai') as category,
                ci.currency,
                count(distinct ci.product_key) as uniqueProducts,
                count(distinct ci.conversion_id) as conversions,
                coalesce(sum(ci.quantity), 0) as unitsSold,
                coalesce(sum(ci.quantity * ci.unit_price), 0) as grossRevenue,
                coalesce(sum(ci.discount_amount), 0) as discountAmount,
                coalesce(sum(ci.line_amount), 0) as netRevenue,
                coalesce(round(sum(ci.line_amount) / nullif(sum(sum(ci.line_amount)) over (partition by ci.currency), 0) * 100, 2), 0) as revenueShare
            from vw_report_conversion_items ci
            where ci.converted_at >= @fromDate
              and ci.converted_at < @toDateExclusive
              and (@campaignId is null or ci.campaign_id = @campaignId)
              and (@publisherId is null or ci.publisher_id = @publisherId)
              and (@advertiserId is null or ci.advertiser_id = @advertiserId)
              and (@productId is null or ci.product_id = @productId)
              and (@productCategory is null or ci.category = @productCategory)
              and ci.conversion_status in (@approvedStatus, @partiallyRefundedStatus, @paidStatus)
            group by coalesce(ci.category, 'Chua phan loai'), ci.currency
            order by netRevenue desc, unitsSold desc
            """;

        return dbExecutor.QueryAsync<ProductCategoryPerformanceView>(sql, BuildParameters(request), cancellationToken: cancellationToken);
    }

    // Dùng cùng cách quy đổi khoảng ngày cho các truy vấn để không lệch số liệu ở biên kỳ.
    private static object BuildParameters(ReportRangeRequest request)
    {
        return new
        {
            fromDate = request.FromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            toDateExclusive = request.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            request.CampaignId,
            request.PublisherId,
            request.AdvertiserId,
            request.ProductId,
            request.ProductCategory,
            approvedStatus = ConversionStatus.Approved,
            partiallyRefundedStatus = ConversionStatus.PartiallyRefunded,
            paidStatus = ConversionStatus.Paid,
            fraudStatus = ConversionStatus.Fraud
        };
    }

    private sealed record MetricRow(
        long Clicks = 0,
        long Conversions = 0,
        decimal Revenue = 0,
        decimal Commission = 0,
        long SuspiciousCount = 0,
        long UnitsSold = 0,
        decimal ProductRevenue = 0,
        long UniqueProducts = 0);
}
