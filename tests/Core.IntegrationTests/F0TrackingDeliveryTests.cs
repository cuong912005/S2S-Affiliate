using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using S2S.Contracts.Postbacks;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.Core.Model.Tracking;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F0TrackingDeliveryTests : PartnerApiFixture
{
    private const string ApiKey = "f0-test-api-key";
    private const string Secret = "f0-test-signature-secret";

    [Fact]
    public async Task EditingLink_RoundTripsSubId_AndSnapshotsEachClick()
    {
        await EditLinkAsync("facebook", "adset-A");
        var first = await ClickAsync();
        await EditLinkAsync("google", "adset-B");
        var second = await ClickAsync();
        var snapshots = await Db.QueryAsync<ClickEntity>("select * from clicks order by clicked_at");
        Assert.Equal(2, snapshots.Count);
        Assert.Equal(("facebook", "adset-A"), (snapshots[0].Source, snapshots[0].SubId));
        Assert.Equal(("google", "adset-B"), (snapshots[1].Source, snapshots[1].SubId));
        Assert.All(snapshots, click => Assert.True(click.SourceSnapshotCaptured));
        Assert.NotEqual(first, second);
        Assert.Equal("adset-A", await Db.QuerySingleAsync<string>(
            "select sub_id from vw_report_clicks where click_id = @id", new { snapshots[0].Id }));
        await EditLinkAsync("google", null);
        var result = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/tracking-links/{Link.Id}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal(JsonValueKind.Null, result.GetProperty("subId").ValueKind);
    }

    [Fact]
    public async Task Click_CommitsOneOutboxEvent_WithStableIdentityAndExistingContract()
    {
        var code = await ClickAsync();
        var click = (await new ClickRepository(Db).GetByClickCodeAsync(code))!;
        var row = await Db.QuerySingleAsync<OutboxRow>("select id, message_key, payload_json from outbox_messages where topic = 'click.received'");
        Assert.NotNull(row);
        using var payload = JsonDocument.Parse(row.PayloadJson);
        Assert.Equal(row.Id, payload.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal(click.Id.ToString(), row.MessageKey);
        Assert.Equal(click.Id, payload.RootElement.GetProperty("clickId").GetGuid());
        Assert.Equal("ClickReceivedEvent", payload.RootElement.GetProperty("eventType").GetString());
        Assert.Equal(2, payload.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("correlationId").GetString()));
    }

    [Fact]
    public async Task ConversionEvent_CarriesOriginalClickContext_AfterLinkEdited()
    {
        await ConfigurePostbackAsync();
        await EditLinkAsync("facebook", "original-ad");
        var code = await ClickAsync();
        var click = (await new ClickRepository(Db).GetByClickCodeAsync(code))!;
        await EditLinkAsync("google", "new-ad");
        await DataAsync(await PostbackAsync(NewRequest(code)));
        var row = await Db.QuerySingleAsync<OutboxRow>("select id, message_key, payload_json from outbox_messages where topic = 'conversion.created'");
        Assert.NotNull(row);
        using var payload = JsonDocument.Parse(row.PayloadJson);
        var value = payload.RootElement;
        Assert.Equal(2, value.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(click.Id, value.GetProperty("clickId").GetGuid());
        Assert.Equal(click.ClickedAt.ToUniversalTime(), value.GetProperty("clickedAt").GetDateTime().ToUniversalTime());
        Assert.Equal(click.IpAddress, value.GetProperty("ipAddress").GetString());
        Assert.Equal(click.UserAgent, value.GetProperty("userAgent").GetString());
        Assert.Equal("VND", value.GetProperty("currency").GetString());
        Assert.Equal("facebook", value.GetProperty("source").GetString());
        Assert.Equal("original-ad", value.GetProperty("subId").GetString());
        Assert.True(value.GetProperty("signatureValid").GetBoolean());
    }

    [Fact]
    public async Task ConcurrentPostbacks_CommitOneConversionItemsAndEvent()
    {
        await ConfigurePostbackAsync();
        var request = NewRequest(await ClickAsync()) with
        {
            Items = [new(null, "sku-1", "First", null, 1, 50), new(null, "sku-2", "Second", null, 1, 50)]
        };
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostbackAsync(request)));
        var data = await Task.WhenAll(responses.Select(DataAsync));
        Assert.Single(data, item => item.GetProperty("code").GetString() == "accepted");
        Assert.Equal(7, data.Count(item => item.GetProperty("code").GetString() == "duplicate_order"));
        Assert.Single(data.Select(item => item.GetProperty("conversionId").GetGuid()).Distinct());
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select count(*)::int from conversion_items"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.created'"));
        var row = (await Db.QuerySingleAsync<OutboxRow>("select id, message_key, payload_json from outbox_messages where topic = 'conversion.created'"))!;
        using var payload = JsonDocument.Parse(row.PayloadJson);
        Assert.Equal(row.Id, payload.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal(data[0].GetProperty("conversionId").GetGuid().ToString(), row.MessageKey);
        Assert.Equal(10, payload.RootElement.GetProperty("commissionAmount").GetDecimal());
    }

    [Fact]
    public async Task ConcurrentDifferentPayloadForSameOrder_ConflictsInsteadOfOverwriting()
    {
        await ConfigurePostbackAsync();
        var request = NewRequest(await ClickAsync());
        var responses = await Task.WhenAll(PostbackAsync(request), PostbackAsync(request with { OrderAmount = 200 }));
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        var conflict = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("duplicate_order_payload_mismatch", await conflict.Content.ReadAsStringAsync());
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.created'"));
    }

    [Fact]
    public async Task RetryWithFreshSignature_AfterRefund_UsesOriginalInputFingerprint()
    {
        await ConfigurePostbackAsync();
        var request = NewRequest(await ClickAsync());
        var created = await DataAsync(await PostbackAsync(request));
        var id = created.GetProperty("conversionId").GetGuid();
        var original = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/conversions/{id}"));
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/conversions/{id}/approve", new { RowVersion = original.GetProperty("rowVersion").GetString() }));
        var approved = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/conversions/{id}"));
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/conversions/{id}/refund",
            new { RefundAmount = 50, Reason = "test partial refund", RowVersion = approved.GetProperty("rowVersion").GetString() }));
        var retry = await DataAsync(await PostbackAsync(request with
        {
            Timestamp = request.Timestamp + 1, MetadataJson = "{\"retry\":true}",
            Currency = "vnd", Status = "SUCCESS", OrderAmount = 100.00m, Items = []
        }));
        Assert.Equal("duplicate_order", retry.GetProperty("code").GetString());
        Assert.Equal(id, retry.GetProperty("conversionId").GetGuid());
        Assert.Equal(5, await Db.QuerySingleAsync<decimal>("select commission_amount from conversions where id = @id", new { id }));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.created'"));
    }

    [Fact]
    public async Task LegacyConversionWithoutFingerprint_PreservesDuplicateResponse()
    {
        await ConfigurePostbackAsync();
        var legacy = await SeedConversionAsync();
        var result = await DataAsync(await PostbackAsync(NewRequest(await ClickAsync()) with { OrderId = legacy.OrderId }));
        Assert.Equal(legacy.Id, result.GetProperty("conversionId").GetGuid());
        Assert.Equal("duplicate_order", result.GetProperty("code").GetString());
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = 'conversion.created'"));
    }

    [Theory]
    [InlineData("click.received")]
    [InlineData("conversion.created")]
    public async Task OutboxFailure_RollsBackItsBusinessRows(string topic)
    {
        await ConfigurePostbackAsync();
        var clickCode = topic == "conversion.created" ? await ClickAsync() : null;
        var condition = topic == "click.received" ? "topic <> 'click.received'" : "topic <> 'conversion.created'";
        await Db.ExecuteCommandAsync($"alter table outbox_messages add constraint f0_fail_outbox check ({condition})");
        var response = clickCode is null
            ? await SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true)
            : await PostbackAsync(NewRequest(clickCode));
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from conversion_items"));
        Assert.Equal(clickCode is null ? 0 : 1, await Db.QuerySingleAsync<int>("select count(*)::int from clicks"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic = @topic", new { topic }));
    }

    [Fact]
    public async Task MigrationRerun_PreservesUnknownLegacySnapshotsAndFingerprints()
    {
        await new ClickRepository(Db).InsertAsync(new ClickEntity
        {
            CampaignId = Campaign.Id, TrackingLinkId = Link.Id, PublisherId = Publisher,
            ClickCode = "legacy-" + Guid.NewGuid().ToString("N"), ClickedAt = DateTime.UtcNow
        });
        var legacy = await SeedConversionAsync();
        await Db.ExecuteScriptAsync("""
            drop view vw_core_conversions;
            drop view vw_report_clicks;
            alter table clicks drop column source, drop column sub_id, drop column source_snapshot_captured;
            alter table conversions drop column postback_payload_hash;
            """);
        await Db.ExecuteScriptAsync(await File.ReadAllTextAsync(Path.Combine(Root, "deploy/database/023_f0_tracking_delivery.sql")));
        await Db.ExecuteScriptAsync(await File.ReadAllTextAsync(Path.Combine(Root, "deploy/database/023_f0_tracking_delivery.sql")));
        Assert.False(await Db.QuerySingleAsync<bool>("select source_snapshot_captured from clicks"));
        Assert.Null(await Db.QuerySingleAsync<string>("select postback_payload_hash from vw_core_conversions where id = @id", new { legacy.Id }));
    }

    private async Task EditLinkAsync(string source, string? subId)
    {
        var current = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/tracking-links/{Link.Id}", user: Publisher, role: SystemRole.Publisher));
        await DataAsync(await SendAsync(HttpMethod.Put, $"/api/v1/tracking-links/{Link.Id}",
            new { Source = source, SubId = subId, Status = 1, RowVersion = current.GetProperty("rowVersion").GetString() }, Publisher, SystemRole.Publisher));
        var updated = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/tracking-links/{Link.Id}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal(subId, updated.GetProperty("subId").GetString());
    }

    private async Task<string> ClickAsync()
    {
        var response = await SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.GetValues("X-Click-Id").Single();
    }

    private Task<int> ConfigurePostbackAsync() => Db.ExecuteCommandAsync(
        "update campaigns set postback_api_key_hash = @hash, postback_secret = @secret where id = @id",
        new { hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ApiKey))).ToLowerInvariant(), secret = Secret, id = Campaign.Id });

    private static PostbackConversionRequest NewRequest(string clickCode) => new(
        clickCode, "f0-" + Guid.NewGuid().ToString("N"), 100, "VND", "success", DateTime.UtcNow, "", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), null);

    private Task<HttpResponseMessage> PostbackAsync(PostbackConversionRequest request)
    {
        var payload = string.Join("|", request.ClickId, request.OrderId, request.OrderAmount.ToString("0.##", CultureInfo.InvariantCulture),
            request.Currency.ToUpperInvariant(), request.Status.ToLowerInvariant(), request.Timestamp.ToString(CultureInfo.InvariantCulture));
        if (request.Items is { Count: > 0 })
        {
            payload = string.Join("|", payload, "", "", "", "", request.Quantity, "");
            payload += "|" + string.Join(";", request.Items.Select(item => string.Join(",", item.ProductId, item.Sku?.Trim(), item.Name?.Trim(), item.Category?.Trim(),
                item.Quantity, item.UnitPrice.ToString("0.##", CultureInfo.InvariantCulture), item.DiscountAmount.ToString("0.##", CultureInfo.InvariantCulture), item.Currency?.Trim().ToUpperInvariant())));
        }
        request = request with { Signature = new HmacSignatureService().Sign(payload, Secret) };
        var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/postbacks/{Campaign.CampaignCode}") { Content = JsonContent.Create(request) };
        message.Headers.Add("X-Api-Key", ApiKey);
        return Client.SendAsync(message);
    }

    private sealed record OutboxRow(Guid Id, string MessageKey, string PayloadJson);
}
