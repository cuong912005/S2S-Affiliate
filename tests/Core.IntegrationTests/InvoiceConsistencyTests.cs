using System.Net;
using Npgsql;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class InvoiceConsistencyTests : PartnerApiFixture
{
    [Theory]
    [InlineData("refund")]
    [InlineData("adjust-revenue")]
    [InlineData("adjust-sale-amount")]
    [InlineData("cancel")]
    [InlineData("mark-fraud")]
    public async Task InvoicedConversion_CannotBeChangedUntilInvoiceIsCancelled(string action)
    {
        var conversion = await SeedConversionAsync();
        var id = await GenerateAsync();
        var response = await SendAsync(HttpMethod.Post, $"/api/v1/conversions/{conversion.Id}/{action}",
            new { RowVersion = Version(conversion.RowVersion), Reason = "Regression", RefundAmount = 500000, Amount = 50000 }, Advertiser, SystemRole.Advertiser);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("conversion_invoiced", await response.Content.ReadAsStringAsync());
        Assert.Equal(100000m, (await new ConversionRepository(Db).GetByIdAsync(conversion.Id))!.CommissionAmount);
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/cancel"));
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/conversions/{conversion.Id}/refund",
            new { RowVersion = Version(conversion.RowVersion), Reason = "Refund after cancellation", RefundAmount = 500000 }, Advertiser, SystemRole.Advertiser));
        var replacement = await GenerateAsync();
        Assert.NotEqual(id, replacement);
        var data = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{replacement}"));
        Assert.Equal(50000m, data.GetProperty("totalAmount").GetDecimal());
        var history = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{id}/lines"));
        Assert.Equal(100000m, history[0].GetProperty("commissionAmount").GetDecimal());
    }

    [Theory]
    [InlineData("commission_amount = 50000")]
    [InlineData("status = 7")]
    [InlineData("currency = 'USD'")]
    public async Task LegacyMismatch_PreventsIssuingAndPayingInvoice(string mutation)
    {
        var conversion = await SeedConversionAsync();
        var id = await GenerateAsync();
        // Bỏ qua kiểm tra nghiệp vụ để mô phỏng dữ liệu không nhất quán từ bản triển khai cũ.
        await Db.ExecuteCommandAsync($"update conversions set {mutation} where id = @id", new { conversion.Id });
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/issue")).StatusCode);
        await Db.ExecuteCommandAsync("update invoices set status = 2 where id = @id", new { id });
        var response = await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/mark-paid", new { PaidAt = DateTime.UtcNow });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("invoice_snapshot_mismatch", await response.Content.ReadAsStringAsync());
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select status from invoices where id = @id", new { id }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.paid'"));
    }

    [Fact]
    public async Task InvoiceGeneration_SeparatesCurrenciesAndIncludesRemainingPartialRefund()
    {
        await SeedConversionAsync("VND");
        await SeedConversionAsync("VND", ConversionStatus.PartiallyRefunded);
        await SeedConversionAsync("USD");
        var vnd = await GenerateAsync("VND");
        var usd = await GenerateAsync("USD");
        Assert.NotEqual(vnd, usd);
        var vndData = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{vnd}"));
        var usdData = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{usd}"));
        Assert.Equal(200000m, vndData.GetProperty("totalAmount").GetDecimal());
        Assert.Equal("VND", vndData.GetProperty("currency").GetString());
        Assert.Equal(100000m, usdData.GetProperty("totalAmount").GetDecimal());
        Assert.Equal("USD", usdData.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task ConcurrentGeneration_ReturnsSameInvoiceWithoutDuplicateLines()
    {
        await SeedConversionAsync();
        var ids = await Task.WhenAll(GenerateAsync(), GenerateAsync());
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from invoice_lines where not is_deleted"));
    }

    [Fact]
    public async Task ConcurrentPayment_CommitsExactlyOnceAndPublishesPaidProjection()
    {
        var conversion = await SeedConversionAsync();
        var id = await GenerateAsync();
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/issue"));
        var responses = await Task.WhenAll(
            SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/mark-paid", new { PaidAt = DateTime.UtcNow, PaymentReference = "test-A" }),
            SendAsync(HttpMethod.Post, $"/api/v1/invoices/{id}/mark-paid", new { PaidAt = DateTime.UtcNow, PaymentReference = "test-B" }));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(ConversionStatus.Paid, (await new ConversionRepository(Db).GetByIdAsync(conversion.Id))!.Status);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.paid'"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from audit_logs where action = 'mark-paid'"));
    }

    [Fact]
    public async Task ConcurrentRefundAndGeneration_PreserveInvoiceSnapshot()
    {
        var conversion = await SeedConversionAsync();
        var generate = GenerateAsync();
        var refund = SendAsync(HttpMethod.Post, $"/api/v1/conversions/{conversion.Id}/refund",
            new { RowVersion = Version(conversion.RowVersion), Reason = "Concurrent refund", RefundAmount = 500000 }, Advertiser, SystemRole.Advertiser);
        await Task.WhenAll(generate, refund);
        Assert.Contains(refund.Result.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        var mismatch = await Db.QuerySingleAsync<int>("""
            select count(*)::int from invoice_lines il join conversions c on c.id = il.conversion_id
            where not il.is_deleted and (il.commission_amount <> c.commission_amount or il.order_amount <> c.order_amount)
            """);
        Assert.Equal(0, mismatch);
    }

    [Fact]
    public async Task CurrencyMigration_RejectsLegacyMixedCurrencyInvoice()
    {
        var first = await SeedConversionAsync("VND");
        var second = await SeedConversionAsync("USD");
        var id = await GenerateAsync();
        await Db.ExecuteCommandAsync("""
            insert into invoice_lines(id, invoice_id, conversion_id, order_id, order_amount, commission_amount, currency, created_at)
            values (@line, @id, @conversion, @order, 1000000, 100000, 'USD', now())
            """, new { line = Guid.NewGuid(), id, conversion = second.Id, order = second.OrderId });
        var migration = await File.ReadAllTextAsync(Path.Combine(Root, "deploy/database/022_invoice_currency.sql"));
        var error = await Assert.ThrowsAsync<PostgresException>(() => Db.ExecuteScriptAsync(migration));
        Assert.Contains("Mixed-currency invoice detected", error.MessageText);
    }
}
