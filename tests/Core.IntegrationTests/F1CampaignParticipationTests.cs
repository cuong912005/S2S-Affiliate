using System.Net;
using System.Text.Json;
using Npgsql;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F1CampaignParticipationTests : PartnerApiFixture
{
    [Fact]
    public async Task ApprovalRequired_BlocksPendingAndRejected_AndOwnerChecksApply()
    {
        var configured = await ConfigureAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await NewLinkAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClickAsync()).StatusCode);
        var app = (await ApplyAsync(configured.GetProperty("termsVersion").GetInt32())).GetProperty("application");
        Assert.Equal(HttpStatusCode.Forbidden, (await ClickAsync()).StatusCode);
        var body = Action(app, "owner-check");
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/approve", body,
            OtherAdvertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/approve", body,
            Advertiser, SystemRole.Advertiser, [Permissions.Campaigns.Read])).StatusCode);
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/reject", body, Advertiser, SystemRole.Advertiser));
        Assert.Equal(HttpStatusCode.Forbidden, (await NewLinkAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClickAsync()).StatusCode);
    }

    [Fact]
    public async Task ApprovalRetry_IsAtomicAndDoesNotDuplicateMembershipAuditOrNotification()
    {
        var configured = await ConfigureAsync();
        var submitted = await ApplyAsync(configured.GetProperty("termsVersion").GetInt32());
        var app = submitted.GetProperty("application");
        var url = $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/approve";
        var body = Action(app, "same-approval");
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SendAsync(HttpMethod.Post, url, body, Advertiser, SystemRole.Advertiser)));
        var result = await Task.WhenAll(responses.Select(DataAsync));
        Assert.Single(result.Select(x => x.GetProperty("membership").GetProperty("id").GetGuid()).Distinct());
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from campaign_memberships where campaign_id=@id and publisher_id=@Publisher", new { id = Campaign.Id, Publisher }));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from audit_logs where action='campaign.application.approve'"));
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from outbox_messages where topic='notification.requested' and payload_json::jsonb->>'eventType'='campaign.application.approve'"));
        Assert.Equal(HttpStatusCode.Redirect, (await ClickAsync()).StatusCode);
        Assert.True((await NewLinkAsync()).IsSuccessStatusCode);
        var conflict = await SendAsync(HttpMethod.Post, url, new { RowVersion = app.GetProperty("rowVersion").GetString(), IdempotencyKey = "same-approval", Reason = "different" }, Advertiser, SystemRole.Advertiser);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var stale = await SendAsync(HttpMethod.Post, url, Action(app, "new-key-stale-version"), Advertiser, SystemRole.Advertiser);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task ApprovalFailure_RollsBackApplicationMembershipAuditAndCommand()
    {
        var c = await ConfigureAsync();
        var app = (await ApplyAsync(c.GetProperty("termsVersion").GetInt32())).GetProperty("application");
        await Db.ExecuteCommandAsync("alter table outbox_messages add constraint f1_fail_approval check (payload_json::jsonb->>'eventType' <> 'campaign.application.approve')");
        var response = await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/approve", Action(app, "approval-rollback"), Advertiser, SystemRole.Advertiser);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select status from campaign_applications where id=@id", new { id = app.GetProperty("id").GetGuid() }));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from campaign_memberships"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from audit_logs where action='campaign.application.approve'"));
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from campaign_participation_commands where idempotency_key='approval-rollback'"));
    }

    [Fact]
    public async Task OpenLegacyLinks_BackfillAndOldClientsWork_ThenSuspendCannotAutoRejoin()
    {
        await Db.ExecuteCommandAsync("update tracking_links set status=2 where id=@id", new { id = OtherLink.Id });
        var script = await File.ReadAllTextAsync(Path.Combine(Root, "deploy/database/024_campaign_participation.sql"));
        await Db.ExecuteScriptAsync(script);
        await Db.ExecuteScriptAsync(script);
        Assert.Equal(1, await Db.QuerySingleAsync<int>("select count(*)::int from campaign_memberships"));
        Assert.Equal("Legacy", await Db.QuerySingleAsync<string>("select origin from campaign_memberships"));
        Assert.Equal(HttpStatusCode.Redirect, (await ClickAsync()).StatusCode);
        Assert.True((await NewLinkAsync()).IsSuccessStatusCode);
        var state = await GetAsync();
        var member = state.GetProperty("membership");
        var suspended = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaign-memberships/{member.GetProperty("id").GetGuid()}/suspend", Action(member, "suspend"), Advertiser, SystemRole.Advertiser));
        Assert.Equal(HttpStatusCode.Forbidden, (await ClickAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await NewLinkAsync()).StatusCode);
        var join = await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/join", new { TermsVersion = state.GetProperty("termsVersion").GetInt32(), IdempotencyKey = "try-rejoin" }, Publisher, SystemRole.Publisher);
        Assert.Equal(HttpStatusCode.Conflict, join.StatusCode);
        var resumed = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaign-memberships/{member.GetProperty("id").GetGuid()}/resume", Action(suspended.GetProperty("membership"), "resume"), Advertiser, SystemRole.Advertiser));
        Assert.Equal("Active", resumed.GetProperty("membership").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Redirect, (await ClickAsync()).StatusCode);
    }

    [Fact]
    public async Task ClickWaitsForMembershipLock_AndSeesCommittedSuspension()
    {
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/join", new { TermsVersion = 1, IdempotencyKey = "join-for-race" }, Publisher, SystemRole.Publisher));
        var schema = await Db.QuerySingleAsync<string>("select current_schema()");
        var connectionString = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
            ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password") { SearchPath = schema }.ConnectionString;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended(@key,0))", connection, tx))
        {
            command.Parameters.AddWithValue("key", $"campaign-membership:{Campaign.Id:D}:{Publisher:D}");
            await command.ExecuteNonQueryAsync();
        }
        await using (var command = new NpgsqlCommand("update campaign_memberships set status=1,updated_at=now() where campaign_id=@cid and publisher_id=@pid", connection, tx))
        {
            command.Parameters.AddWithValue("cid", Campaign.Id); command.Parameters.AddWithValue("pid", Publisher);
            await command.ExecuteNonQueryAsync();
        }
        var click = ClickAsync();
        await Task.Delay(150);
        Assert.False(click.IsCompleted);
        await tx.CommitAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await click.WaitAsync(TimeSpan.FromSeconds(10))).StatusCode);
        Assert.Equal(0, await Db.QuerySingleAsync<int>("select count(*)::int from clicks"));
    }

    [Fact]
    public async Task SearchScopesAndHistoricalTerms_AreStableAcrossConfigurationChanges()
    {
        var configured = await ConfigureAsync();
        var version = configured.GetProperty("termsVersion").GetInt32();
        await ApplyAsync(version);
        var before = await Db.QuerySingleAsync<string>("select content from campaign_terms where campaign_id=@id and version=@version", new { id = Campaign.Id, version });
        await ConfigureAsync("new terms after application");
        Assert.Equal(before, await Db.QuerySingleAsync<string>("select content from campaign_terms where campaign_id=@id and version=@version", new { id = Campaign.Id, version }));
        Assert.Equal(version, await Db.QuerySingleAsync<int>("select terms_version from campaign_applications"));
        var terms = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/participation/terms/{version}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal(before, terms.GetProperty("content").GetString());
        var other = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaign-applications/search", new { }, OtherPublisher, SystemRole.Publisher));
        Assert.Empty(other.GetProperty("items").EnumerateArray());
        foreach (var (id, role) in new[] { (Publisher, SystemRole.Publisher), (Advertiser, SystemRole.Advertiser), (Admin, SystemRole.Admin) })
        {
            var result = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaign-applications/search", new { }, id, role));
            Assert.Single(result.GetProperty("items").EnumerateArray());
            await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaign-memberships/search", new { }, id, role));
        }
        var staleTerms = await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/applications", new { ChannelUrl = "https://publisher.example", TrafficType = "Website", TermsVersion = version, IdempotencyKey = "old-terms" }, OtherPublisher, SystemRole.Publisher);
        Assert.Equal(HttpStatusCode.Conflict, staleTerms.StatusCode);
        await Assert.ThrowsAsync<PostgresException>(() => Db.ExecuteCommandAsync("update campaign_terms set content='modified' where campaign_id=@id", new { id = Campaign.Id }));
    }

    [Fact]
    public async Task WithdrawLeaveResume_RequireOwnerAndCurrentState()
    {
        var configured = await ConfigureAsync();
        var app = (await ApplyAsync(configured.GetProperty("termsVersion").GetInt32())).GetProperty("application");
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/withdraw", Action(app, "wrong-withdraw"), OtherPublisher, SystemRole.Publisher)).StatusCode);
        var withdrawn = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaign-applications/{app.GetProperty("id").GetGuid()}/withdraw", Action(app, "withdraw"), Publisher, SystemRole.Publisher));
        Assert.Equal("Withdrawn", withdrawn.GetProperty("application").GetProperty("status").GetString());
        var open = await ConfigureAsync("open-terms", "Open");
        var joined = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/join", new { TermsVersion = open.GetProperty("termsVersion").GetInt32(), IdempotencyKey = "join" }, Publisher, SystemRole.Publisher));
        var member = joined.GetProperty("membership");
        var left = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaign-memberships/{member.GetProperty("id").GetGuid()}/leave", Action(member, "leave"), Publisher, SystemRole.Publisher));
        Assert.Equal("Left", left.GetProperty("membership").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await ClickAsync()).StatusCode);
    }

    private Task<HttpResponseMessage> ClickAsync() => SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true);
    private Task<HttpResponseMessage> NewLinkAsync() => SendAsync(HttpMethod.Post, "/api/v1/tracking-links", new { CampaignId = Campaign.Id, Source = "membership-test" }, Publisher, SystemRole.Publisher);
    private async Task<JsonElement> GetAsync() => await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/participation", user: Publisher, role: SystemRole.Publisher));
    private async Task<JsonElement> ConfigureAsync(string terms = "F1 immutable terms", string mode = "ApprovalRequired")
    {
        var current = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/participation", user: Advertiser, role: SystemRole.Advertiser));
        return await DataAsync(await SendAsync(HttpMethod.Put, $"/api/v1/campaigns/{Campaign.Id}/participation", new { ParticipationMode = mode, TermsContent = terms, RowVersion = current.GetProperty("rowVersion").GetString(), IdempotencyKey = Guid.NewGuid().ToString("N") }, Advertiser, SystemRole.Advertiser));
    }
    private async Task<JsonElement> ApplyAsync(int version) => await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/applications", new { ChannelUrl = "https://publisher.example/channel", TrafficType = "Website", TermsVersion = version, IdempotencyKey = Guid.NewGuid().ToString("N") }, Publisher, SystemRole.Publisher));
    private static object Action(JsonElement resource, string key) => new { RowVersion = resource.GetProperty("rowVersion").GetString(), Reason = "Membership test", IdempotencyKey = key };
}
