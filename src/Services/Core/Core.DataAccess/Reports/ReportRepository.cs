using S2S.Contracts.Reports;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Reports;

public sealed class ReportRepository(IDbExecutor dbExecutor) : IReportRepository
{
    public async Task<ReportMetricView> GetMetricAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                (select count(1)
                 from clicks c
                 where c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@campaignId is null or c.campaign_id = @campaignId)
                   and (@publisherId is null or c.publisher_id = @publisherId)
                   and c.is_deleted = false) as clicks,
                (select count(1)
                 from conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and cv.is_deleted = false) as conversions,
                (select coalesce(sum(cv.order_amount), 0)
                 from conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and cv.status in (@approvedStatus, @paidStatus)
                   and cv.is_deleted = false) as revenue,
                (select coalesce(sum(cv.commission_amount), 0)
                 from conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and cv.status in (@approvedStatus, @paidStatus)
                   and cv.is_deleted = false) as commission,
                (select count(1)
                 from conversions cv
                 where cv.converted_at >= @fromDate
                   and cv.converted_at < @toDateExclusive
                   and (@campaignId is null or cv.campaign_id = @campaignId)
                   and (@publisherId is null or cv.publisher_id = @publisherId)
                   and cv.status = @fraudStatus
                   and cv.is_deleted = false) as suspiciousCount
            """;

        var row = await dbExecutor.QuerySingleAsync<MetricRow>(sql, BuildParameters(request), cancellationToken: cancellationToken)
            ?? new MetricRow();
        var rate = row.Clicks <= 0 ? 0 : Math.Round((decimal)row.Conversions / row.Clicks * 100, 2);
        return new ReportMetricView(row.Clicks, row.Conversions, rate, row.Revenue, row.Commission, row.SuspiciousCount);
    }

    public Task<IReadOnlyList<ReportBreakdownView>> GetCampaignBreakdownAsync(ReportRangeRequest request, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select
                cv.campaign_id as campaignId,
                null::uuid as publisherId,
                (select count(1)
                 from clicks c
                 where c.campaign_id = cv.campaign_id
                   and c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@publisherId is null or c.publisher_id = @publisherId)
                   and c.is_deleted = false) as clicks,
                count(1) as conversions,
                coalesce(sum(case when cv.status in (@approvedStatus, @paidStatus) then cv.order_amount else 0 end), 0) as revenue,
                coalesce(sum(case when cv.status in (@approvedStatus, @paidStatus) then cv.commission_amount else 0 end), 0) as commission
            from conversions cv
            where cv.converted_at >= @fromDate
              and cv.converted_at < @toDateExclusive
              and (@campaignId is null or cv.campaign_id = @campaignId)
              and (@publisherId is null or cv.publisher_id = @publisherId)
              and cv.is_deleted = false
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
                 from clicks c
                 where c.publisher_id = cv.publisher_id
                   and c.clicked_at >= @fromDate
                   and c.clicked_at < @toDateExclusive
                   and (@campaignId is null or c.campaign_id = @campaignId)
                   and c.is_deleted = false) as clicks,
                count(1) as conversions,
                coalesce(sum(case when cv.status in (@approvedStatus, @paidStatus) then cv.order_amount else 0 end), 0) as revenue,
                coalesce(sum(case when cv.status in (@approvedStatus, @paidStatus) then cv.commission_amount else 0 end), 0) as commission
            from conversions cv
            where cv.converted_at >= @fromDate
              and cv.converted_at < @toDateExclusive
              and (@campaignId is null or cv.campaign_id = @campaignId)
              and (@publisherId is null or cv.publisher_id = @publisherId)
              and cv.publisher_id is not null
              and cv.is_deleted = false
            group by cv.publisher_id
            order by commission desc
            """;

        return dbExecutor.QueryAsync<ReportBreakdownView>(sql, BuildParameters(request), cancellationToken: cancellationToken);
    }

    private static object BuildParameters(ReportRangeRequest request)
    {
        return new
        {
            fromDate = request.FromDate.ToDateTime(TimeOnly.MinValue),
            toDateExclusive = request.ToDate.AddDays(1).ToDateTime(TimeOnly.MinValue),
            request.CampaignId,
            request.PublisherId,
            approvedStatus = ConversionStatus.Approved,
            paidStatus = ConversionStatus.Paid,
            fraudStatus = ConversionStatus.Fraud
        };
    }

    private sealed record MetricRow(
        long Clicks = 0,
        long Conversions = 0,
        decimal Revenue = 0,
        decimal Commission = 0,
        long SuspiciousCount = 0);
}
