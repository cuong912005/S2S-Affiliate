using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using S2S.Contracts.Reports;
using S2S.Core.Business.Reports;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class RevenueReportTests : PartnerApiFixture
{
    private static ReportRangeRequest Period => new(DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)));

    private async Task<JsonElement> GridAsync(RevenueGridRequest request, Guid? user = null, SystemRole role = SystemRole.Admin)
        => await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/reports/revenue-grid", request, user, role));

    private Task<int> ProjectAsync() => Db.QuerySingleAsync<int>("select process_report_orders(100)");

    private Task InsertLineAsync(Guid conversionId, string sku, decimal amount, string currency = "VND")
        => Db.ExecuteCommandAsync("""
            insert into conversion_items(id, conversion_id, sku, product_name, category, quantity,
                unit_price, discount_amount, line_amount, currency, created_at)
            values(gen_random_uuid(), @conversionId, @sku, @sku, 'Test', 1, @amount, 0, @amount, @currency, now())
            """, new { conversionId, sku, amount, currency });

    [Fact]
    public async Task HeaderAndLineReportsReconcileAfterProjectionAndRefund()
    {
        var conversion = await SeedConversionAsync();
        await InsertLineAsync(conversion.Id, "A", 600000);
        await InsertLineAsync(conversion.Id, "B", 400000);
        var summary = new RevenueGridRequest(Period, "campaign");
        var detail = new RevenueGridRequest(Period with { CampaignId = Campaign.Id }, "line", ConversionId: conversion.Id);
        Assert.Equal(0, (await GridAsync(summary)).GetProperty("totalRows").GetInt64());
        Assert.Equal(1, await ProjectAsync());

        var first = (await GridAsync(summary)).GetProperty("items")[0];
        Assert.Equal(1, first.GetProperty("orders").GetInt64());
        Assert.Equal(1000000m, first.GetProperty("revenue").GetDecimal());
        var lines = (await GridAsync(detail)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(1000000m, lines.Sum(line => line.GetProperty("revenue").GetDecimal()));
        Assert.Equal(100000m, lines.Sum(line => line.GetProperty("commission").GetDecimal()));
        Assert.Equal(600000m, (await GridAsync(detail with { Product = "A" })).GetProperty("totals")[0].GetProperty("revenue").GetDecimal());

        await Db.ExecuteCommandAsync("update conversions set status=8, order_amount=800000, refunded_amount=200000, commission_amount=80000 where id=@id", new { conversion.Id });
        Assert.Equal(1000000m, (await GridAsync(summary)).GetProperty("items")[0].GetProperty("revenue").GetDecimal());
        // Concurrent drains cannot double count a conversion.
        var batches = await Task.WhenAll(ProjectAsync(), ProjectAsync());
        Assert.Equal(1, batches.Sum());
        var refunded = await GridAsync(detail);
        Assert.Equal(2, refunded.GetProperty("totalRows").GetInt64());
        var total = refunded.GetProperty("totals")[0];
        Assert.Equal(1, total.GetProperty("orders").GetInt64());
        Assert.Equal(800000m, total.GetProperty("revenue").GetDecimal());
        Assert.Equal(200000m, total.GetProperty("refundedAmount").GetDecimal());
        Assert.Equal(80000m, total.GetProperty("commission").GetDecimal());
        Assert.Equal(1, (await GridAsync(detail with { GroupBy = "order" })).GetProperty("totalRows").GetInt64());
        Assert.Equal(2, (await GridAsync(detail with { GroupBy = "product" })).GetProperty("totalRows").GetInt64());
    }

    [Fact]
    public async Task ReportScopesAndCurrencyBucketsApplyToAllGroupsAndExport()
    {
        var own = await SeedConversionAsync();
        var other = await SeedConversionAsync("USD");
        await Db.ExecuteCommandAsync("update conversions set publisher_id=@publisher, campaign_id=@campaign where id=@id",
            new { publisher = OtherPublisher, campaign = OtherCampaign.Id, other.Id });
        await InsertLineAsync(other.Id, "foreign", 20, "EUR");
        await ProjectAsync();
        var request = new RevenueGridRequest(Period, "publisher");
        var all = await GridAsync(request);
        Assert.Equal(2, all.GetProperty("totals").GetArrayLength());
        var publisher = await GridAsync(request with { Range = Period with { PublisherId = OtherPublisher } }, Publisher, SystemRole.Publisher);
        Assert.Equal(1, publisher.GetProperty("totalRows").GetInt64());
        Assert.Equal(Publisher, publisher.GetProperty("items")[0].GetProperty("publisherId").GetGuid());
        var advertiser = await GridAsync(request with { ConversionId = other.Id }, Advertiser, SystemRole.Advertiser);
        Assert.Equal(0, advertiser.GetProperty("totalRows").GetInt64());

        var lines = (await GridAsync(request with { GroupBy = "line", ConversionId = other.Id })).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Single(lines.Where(row => row.GetProperty("isPlaceholder").GetBoolean()));
        Assert.Equal(other.OrderAmount, lines.Sum(row => row.GetProperty("revenue").GetDecimal()));

        var export = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/reports/export",
            new ExportReportRequest("publisher:revenue-grid", Period, "csv", request with { GroupBy = "line" }),
            Publisher, SystemRole.Publisher));
        var taskId = export.GetProperty("taskId").GetGuid();
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReportCsvExportProcessor>().ProcessAsync(taskId);
        var file = await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{taskId}/download", user: Publisher, role: SystemRole.Publisher);
        Assert.True(file.IsSuccessStatusCode);
        var csv = await file.Content.ReadAsStringAsync();
        Assert.Contains(own.OrderId, csv);
        Assert.DoesNotContain(other.OrderId, csv);
    }

    [Fact]
    public async Task SourceRollbackAndProjectionFailurePreserveDurableWorkAndLastCompleteSnapshot()
    {
        var order = await SeedConversionAsync();
        await InsertLineAsync(order.Id, "A", order.OrderAmount);
        await ProjectAsync();
        var factory = Services.GetRequiredService<IUnitOfWorkFactory>();
        await using (var transaction = await factory.BeginAsync())
        {
            await Db.ExecuteCommandAsync("update conversions set status=3 where id=@id", new { order.Id }, transaction.Transaction);
            await transaction.RollbackAsync();
        }
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from report_order_pending"));
        await Db.ExecuteScriptAsync("""
            create function fail_projection() returns trigger language plpgsql as $$
            begin raise exception 'test projection failure'; end $$;
            create trigger fail_projection before insert on report_order_items
            for each row execute function fail_projection();
            """);
        await Db.ExecuteCommandAsync("update conversions set status=3 where id=@id", new { order.Id });
        Assert.Equal(0, await ProjectAsync());
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select attempts from report_order_pending where conversion_id=@id", new { order.Id }));
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select conversion_status from report_orders where conversion_id=@id", new { order.Id }));
        await Db.ExecuteScriptAsync("drop trigger fail_projection on report_order_items; update report_order_pending set next_attempt_at=now();");
        Assert.Equal(1, await ProjectAsync());
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*) from report_order_pending"));
        Assert.Equal(0m, (await GridAsync(new RevenueGridRequest(Period, "order"))).GetProperty("totals")[0].GetProperty("revenue").GetDecimal());
    }
}
