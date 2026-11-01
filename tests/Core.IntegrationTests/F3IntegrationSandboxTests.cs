using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using S2S.Contracts.Integrations;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.Postbacks;
using S2S.Core.DataAccess.Repositories.Integrations;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F3IntegrationSandboxTests : PartnerApiFixture
{
    [Fact]
    public async Task SessionCredentials_AreOneTimeScopedAndIdempotent()
    {
        var request = new CreateIntegrationSessionRequest("same-session");
        var created = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", request, Advertiser, SystemRole.Advertiser));
        var repeated = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", request, Advertiser, SystemRole.Advertiser));
        Assert.Equal(created.GetProperty("session").GetProperty("id").GetGuid(), repeated.GetProperty("session").GetProperty("id").GetGuid());
        Assert.True(repeated.GetProperty("replayed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, repeated.GetProperty("apiKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, repeated.GetProperty("secret").ValueKind);
        var sessions = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", user: Advertiser, role: SystemRole.Advertiser));
        Assert.DoesNotContain("apiKey", sessions.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", sessions.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", request with { ExpiresInMinutes = 120 }, Advertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", request, OtherAdvertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/integration-tests", user: Publisher, role: SystemRole.Publisher)).StatusCode);
    }

    [Fact]
    public async Task Sandbox_ConcurrentRetryIsStable_AndNeverWritesProduction()
    {
        var session = await SessionAsync();
        var click = await ClickAsync(session.Id, "same-click");
        Assert.Equal(click, await ClickAsync(session.Id, "same-click"));
        var request = Request(click);
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SandboxAsync(session, request)));
        var results = await Task.WhenAll(responses.Select(DataAsync));
        Assert.Single(results, row => row.GetProperty("code").GetString() == "accepted");
        Assert.Equal(5, results.Count(row => row.GetProperty("code").GetString() == "duplicate_order"));
        Assert.Single(results.Select(row => row.GetProperty("orderId").GetGuid()).Distinct());
        Assert.All(results, row => Assert.Equal(10, row.GetProperty("commissionAmount").GetDecimal()));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from clicks"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from invoices"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from sandbox_orders"));
        Assert.Equal(6, await Db.QuerySingleAsync<int>("select count(*)::int from postback_attempts where environment='Sandbox'"));
        var changed = await DataAsync(await SandboxAsync(session, request with { OrderAmount = 200 }));
        Assert.False(changed.GetProperty("accepted").GetBoolean());
        Assert.Equal("duplicate_order_payload_mismatch", changed.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("bad-key", "invalid_api_key")]
    [InlineData("bad-hmac", "invalid_signature")]
    [InlineData("old-timestamp", "invalid_timestamp")]
    [InlineData("bad-click", "click_not_found")]
    [InlineData("bad-status", "unsupported_conversion_status")]
    [InlineData("bad-quantity", "invalid_quantity")]
    public async Task NegativePresets_RunSharedValidators_AndRecordTheFailedStep(string preset, string code)
    {
        var session = await SessionAsync();
        var request = Request(await ClickAsync(session.Id));
        request = preset switch
        {
            "old-timestamp" => request with { Timestamp = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds() },
            "bad-click" => request with { ClickId = "sc_missing" },
            "bad-status" => request with { Status = "rejected" },
            "bad-quantity" => request with { Quantity = 0 },
            _ => request
        };
        var result = await DataAsync(await SandboxAsync(session, request, preset != "bad-hmac", preset == "bad-key" ? "wrong-key" : null));
        Assert.False(result.GetProperty("accepted").GetBoolean());
        Assert.Equal(code, result.GetProperty("code").GetString());
        Assert.False(result.GetProperty("steps").EnumerateArray().Last().GetProperty("passed").GetBoolean());
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from sandbox_orders"));
    }

    [Fact]
    public async Task SessionScopeAndRevocation_RejectCrossOwnerAndCrossSessionClicks()
    {
        var first = await SessionAsync(); var second = await SessionAsync();
        var firstClick = await ClickAsync(first.Id);
        var wrongSession = await DataAsync(await SandboxAsync(second, Request(firstClick)));
        Assert.Equal("click_not_found", wrongSession.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/integration-tests/{first.Id}/clicks", new { IdempotencyKey = "other" }, OtherAdvertiser, SystemRole.Advertiser)).StatusCode);
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/integration-tests/{first.Id}/revoke", user: Advertiser, role: SystemRole.Advertiser));
        Assert.Equal("", await Db.QuerySingleAsync<string>("select secret from integration_test_sessions where id=@id", new { id = first.Id }));
        Assert.Equal(HttpStatusCode.Conflict, (await SandboxAsync(first, Request(firstClick))).StatusCode);
        await Db.ExecuteCommandAsync("update integration_test_sessions set expires_at=now()-interval '1 minute' where id=@id", new { id = second.Id });
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(HttpMethod.Post, $"/api/v1/integration-tests/{second.Id}/clicks", new { IdempotencyKey = "expired" }, Advertiser, SystemRole.Advertiser)).StatusCode);
    }

    [Fact]
    public async Task SandboxCommission_UsesSessionSnapshot_AndCatalogRejectsOtherOwner()
    {
        var session = await SessionAsync();
        await Db.ExecuteCommandAsync("update campaigns set commission_value=40 where id=@id", new { Campaign.Id });
        var request = Request(await ClickAsync(session.Id));
        var result = await DataAsync(await SandboxAsync(session, request));
        Assert.Equal(10, result.GetProperty("commissionAmount").GetDecimal());
        var unavailable = await DataAsync(await SandboxAsync(session, request with { OrderId = "catalog-foreign", ProductId = Guid.NewGuid() }));
        Assert.Equal("product_not_available", unavailable.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ProductionAttemptLog_RedactsInputs_AndFailureCannotUndoCommittedPostback()
    {
        const string apiKey = "f3-production-key"; const string secret = "f3-production-secret";
        await Db.ExecuteCommandAsync("update campaigns set postback_api_key_hash=@hash,postback_secret=@secret where id=@id",
            new { hash = LegacyPostbackProtocol.HashKey(apiKey), secret, Campaign.Id });
        var clickResponse = await SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true);
        var request = Request(clickResponse.Headers.GetValues("X-Click-Id").Single()) with { MetadataJson = "{\"private\":\"f3-private-payload\"}" };
        var accepted = await DataAsync(await ProductionAsync(request, apiKey, secret));
        var failed = await ProductionAsync(request with { OrderId = "invalid-signature-order" }, apiKey, "wrong-secret");
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        var logs = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/postback-attempts/search", new PostbackAttemptSearch(), Advertiser, SystemRole.Advertiser));
        var text = logs.GetRawText();
        Assert.Equal(2, logs.GetProperty("totalItems").GetInt64());
        Assert.Single(logs.GetProperty("items").EnumerateArray(), row => row.GetProperty("accepted").GetBoolean());
        Assert.Contains("accepted", text); Assert.Contains("invalid_signature", text);
        Assert.DoesNotContain(apiKey, text); Assert.DoesNotContain(secret, text);
        Assert.DoesNotContain(request.OrderId, text); Assert.DoesNotContain("f3-private-payload", text);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/postback-attempts/search", new PostbackAttemptSearch(), OtherAdvertiser, SystemRole.Advertiser)).StatusCode);
        await Db.ExecuteCommandAsync("alter table postback_attempts add constraint f3_log_failure check(environment<>'Production') not valid");
        var second = await DataAsync(await ProductionAsync(request with { OrderId = "committed-without-log" }, apiKey, secret));
        Assert.True(second.GetProperty("accepted").GetBoolean());
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
        Assert.Equal(2, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic='conversion.created'"));
        Assert.NotEqual(accepted.GetProperty("conversionId").GetGuid(), second.GetProperty("conversionId").GetGuid());
    }

    [Fact]
    public async Task SandboxIdsCannotBeUsedInProduction_AndRetentionRemovesOldLogs()
    {
        var session = await SessionAsync(); var click = await ClickAsync(session.Id);
        const string key = "f3-key"; const string secret = "f3-secret";
        await Db.ExecuteCommandAsync("update campaigns set postback_api_key_hash=@hash,postback_secret=@secret where id=@id",
            new { hash = LegacyPostbackProtocol.HashKey(key), secret, Campaign.Id });
        var response = await ProductionAsync(Request(click), key, secret);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("click_not_found", await response.Content.ReadAsStringAsync());
        await Db.ExecuteCommandAsync("update postback_attempts set occurred_at=now()-interval '31 days'");
        await new IntegrationSandboxRepository(Db).PurgeExpiredAsync(CancellationToken.None);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from postback_attempts"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from conversions"));
    }

    private async Task<Session> SessionAsync()
    {
        var data = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/integration-tests",
            new CreateIntegrationSessionRequest(Guid.NewGuid().ToString("N")), Advertiser, SystemRole.Advertiser));
        return new(data.GetProperty("session").GetProperty("id").GetGuid(), data.GetProperty("apiKey").GetString()!, data.GetProperty("secret").GetString()!);
    }
    private async Task<string> ClickAsync(Guid sessionId, string? key = null)
    {
        var data = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/integration-tests/{sessionId}/clicks", new CreateSandboxClickRequest(key ?? Guid.NewGuid().ToString("N")), Advertiser, SystemRole.Advertiser));
        return data.GetProperty("clickCode").GetString()!;
    }
    private static PostbackConversionRequest Request(string click) => new(click, "test-" + Guid.NewGuid().ToString("N"), 100, "VND", "success", DateTime.UtcNow, "bad-signature", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), null);
    private async Task<HttpResponseMessage> SandboxAsync(Session session, PostbackConversionRequest request, bool sign = true, string? apiKey = null)
    {
        if (sign) request = request with { Signature = new HmacSignatureService().Sign(LegacyPostbackProtocol.BuildSignaturePayload(request), session.Secret) };
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/integration-tests/{session.Id}/postbacks") { Content = JsonContent.Create(request) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(Advertiser, SystemRole.Advertiser));
        message.Headers.Add("X-Sandbox-Api-Key", apiKey ?? session.ApiKey);
        return await Client.SendAsync(message);
    }
    private async Task<HttpResponseMessage> ProductionAsync(PostbackConversionRequest request, string apiKey, string secret)
    {
        request = request with { Signature = new HmacSignatureService().Sign(LegacyPostbackProtocol.BuildSignaturePayload(request), secret) };
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/postbacks/{Campaign.CampaignCode}") { Content = JsonContent.Create(request) };
        message.Headers.Add("X-Api-Key", apiKey);
        return await Client.SendAsync(message);
    }
    private sealed record Session(Guid Id, string ApiKey, string Secret);
}
