using System.Net;
using S2S.Core.DataAccess.Repositories.Campaigns;
using S2S.Core.DataAccess.Repositories.Tracking;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class PartnerAuthorizationTests : PartnerApiFixture
{
    [Fact]
    public async Task Policies_Return401WithoutToken_403WithoutExactPermission()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/v1/campaigns/search", new { }, anonymous: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/campaigns/search", new { }, permissions: [])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/v1/campaigns/{Campaign.Id}?rowVersion={Version(Campaign.RowVersion)}",
            permissions: ["campaigns.read"])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/v1/tracking-links/{Link.Id}?rowVersion={Version(Link.RowVersion)}",
            user: Publisher, role: SystemRole.Publisher, permissions: ["tracking-links.read"])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/v1/users/{OtherPublisher}?rowVersion=unversioned",
            permissions: ["users.read"])).StatusCode);
    }

    [Fact]
    public async Task Advertiser_CannotSearchReadOrMutateAnotherCampaign()
    {
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaigns/search", new { }, Advertiser, SystemRole.Advertiser));
        Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.All(data.GetProperty("items").EnumerateArray(), row => Assert.Equal(Advertiser, row.GetProperty("advertiserId").GetGuid()));
        var forgedFilter = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaigns/search",
            new { Conditions = new[] { new { Field = "advertiserId", Operator = 0, Value = OtherAdvertiser } } }, Advertiser, SystemRole.Advertiser));
        Assert.Equal(0, forgedFilter.GetProperty("totalItems").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{OtherCampaign.Id}", user: Advertiser, role: SystemRole.Advertiser)).StatusCode);
        foreach (var action in new[] { "activate", "pause", "end", "postback-credential/rotate" })
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{OtherCampaign.Id}/{action}",
                new { RowVersion = Version(OtherCampaign.RowVersion) }, Advertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"/api/v1/campaigns/{OtherCampaign.Id}",
            new { Name = "Hijacked", LandingUrl = "https://attacker.example", StartDate = OtherCampaign.StartDate,
                RowVersion = Version(OtherCampaign.RowVersion) }, Advertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"/api/v1/campaigns/{OtherCampaign.Id}/commission",
            new { CommissionType = 1, CommissionValue = 90, RowVersion = Version(OtherCampaign.RowVersion) }, Advertiser, SystemRole.Advertiser)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete,
            $"/api/v1/campaigns/{OtherCampaign.Id}?rowVersion={Version(OtherCampaign.RowVersion)}", user: Advertiser, role: SystemRole.Advertiser)).StatusCode);
        Assert.Equal(10m, (await new CampaignRepository(Db).GetByIdAsync(OtherCampaign.Id))!.CommissionValue);
    }

    [Fact]
    public async Task Publisher_CatalogOnlyShowsAvailableCampaigns_AndCanCreateOwnLink()
    {
        var draft = await SeedCampaignAsync(Advertiser, CampaignStatus.Draft);
        var paused = await SeedCampaignAsync(Advertiser, CampaignStatus.Paused);
        var future = await SeedCampaignAsync(Advertiser);
        var expired = await SeedCampaignAsync(Advertiser);
        await Db.ExecuteCommandAsync("update campaigns set start_date = current_date + 1 where id = @id", new { future.Id });
        await Db.ExecuteCommandAsync("update campaigns set end_date = current_date - 1 where id = @id", new { expired.Id });
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaigns/search",
            new { Conditions = new[] { new { Field = "status", Operator = 0, Value = 1 } } }, Publisher, SystemRole.Publisher));
        var ids = data.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToArray();
        Assert.Contains(Campaign.Id, ids);
        Assert.DoesNotContain(draft.Id, ids);
        Assert.DoesNotContain(paused.Id, ids);
        Assert.DoesNotContain(future.Id, ids);
        Assert.DoesNotContain(expired.Id, ids);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{draft.Id}", user: Publisher, role: SystemRole.Publisher)).StatusCode);
        var created = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/tracking-links",
            new { CampaignId = Campaign.Id, Source = "test", SubId = "ad-1" }, Publisher, SystemRole.Publisher));
        Assert.Equal(Publisher, (await new TrackingLinkRepository(Db).GetByIdAsync(created.GetProperty("id").GetGuid()))!.PublisherId);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/pause",
            new { RowVersion = Version(Campaign.RowVersion) }, Publisher, SystemRole.Publisher)).StatusCode);
    }

    [Fact]
    public async Task Publisher_CannotReadUpdateDisableOrDeleteAnotherLink_AdminCanRead()
    {
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/tracking-links/search", new { }, Publisher, SystemRole.Publisher));
        Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.All(data.GetProperty("items").EnumerateArray(), row => Assert.Equal(Publisher, row.GetProperty("publisherId").GetGuid()));
        var forgedFilter = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/tracking-links/search",
            new { Conditions = new[] { new { Field = "publisherId", Operator = 0, Value = OtherPublisher } } }, Publisher, SystemRole.Publisher));
        Assert.Equal(0, forgedFilter.GetProperty("totalItems").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/tracking-links/{OtherLink.Id}", user: Publisher, role: SystemRole.Publisher)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"/api/v1/tracking-links/{OtherLink.Id}",
            new { Source = "Hijacked", Status = 2, RowVersion = Version(OtherLink.RowVersion) }, Publisher, SystemRole.Publisher)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/v1/tracking-links/{OtherLink.Id}/disable",
            new { RowVersion = Version(OtherLink.RowVersion) }, Publisher, SystemRole.Publisher)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete,
            $"/api/v1/tracking-links/{OtherLink.Id}?rowVersion={Version(OtherLink.RowVersion)}", user: Publisher, role: SystemRole.Publisher)).StatusCode);
        await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/tracking-links/{OtherLink.Id}"));
        Assert.Equal(TrackingLinkStatus.Active, (await new TrackingLinkRepository(Db).GetByIdAsync(OtherLink.Id))!.Status);
    }

    [Fact]
    public async Task Advertiser_CanCreateUpdateAndDeleteOwnCampaign()
    {
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/campaigns", new
        {
            Name = "Owned campaign", LandingUrl = "https://merchant.example/offer", StartDate = Campaign.StartDate,
            CommissionType = 1, CommissionValue = 10
        }, Advertiser, SystemRole.Advertiser));
        var id = data.GetProperty("id").GetGuid();
        var detail = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{id}", user: Advertiser, role: SystemRole.Advertiser));
        await DataAsync(await SendAsync(HttpMethod.Put, $"/api/v1/campaigns/{id}", new
        {
            Name = "Updated own campaign", LandingUrl = "https://merchant.example/updated", StartDate = Campaign.StartDate,
            RowVersion = detail.GetProperty("rowVersion").GetString()
        }, Advertiser, SystemRole.Advertiser));
        var updated = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{id}", user: Advertiser, role: SystemRole.Advertiser));
        Assert.Equal("Updated own campaign", updated.GetProperty("name").GetString());
        var version = Uri.EscapeDataString(updated.GetProperty("rowVersion").GetString()!);
        await DataAsync(await SendAsync(HttpMethod.Delete, $"/api/v1/campaigns/{id}?rowVersion={version}", user: Advertiser, role: SystemRole.Advertiser));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{id}", user: Advertiser, role: SystemRole.Advertiser)).StatusCode);
    }

    [Fact]
    public async Task Publisher_CanUpdateDisableAndDeleteOwnLink()
    {
        await DataAsync(await SendAsync(HttpMethod.Put, $"/api/v1/tracking-links/{Link.Id}",
            new { Source = "Own edit", Status = 1, RowVersion = Version(Link.RowVersion) }, Publisher, SystemRole.Publisher));
        var updated = (await new TrackingLinkRepository(Db).GetByIdAsync(Link.Id))!;
        await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/tracking-links/{Link.Id}/disable",
            new { RowVersion = Version(updated.RowVersion) }, Publisher, SystemRole.Publisher));
        updated = (await new TrackingLinkRepository(Db).GetByIdAsync(Link.Id))!;
        Assert.Equal(TrackingLinkStatus.Disabled, updated.Status);
        await DataAsync(await SendAsync(HttpMethod.Delete,
            $"/api/v1/tracking-links/{Link.Id}?rowVersion={Uri.EscapeDataString(Version(updated.RowVersion))}", user: Publisher, role: SystemRole.Publisher));
        Assert.Null(await new TrackingLinkRepository(Db).GetByIdAsync(Link.Id));
    }

    [Fact]
    public async Task Publisher_CannotReadAnotherInvoiceIncludingLinesAndDownload()
    {
        await SeedConversionAsync();
        var id = await GenerateAsync();
        foreach (var suffix in new[] { "", "/lines", "/download" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{id}{suffix}", user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);
            await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/invoices/{id}{suffix}", user: Publisher, role: SystemRole.Publisher));
        }
        var data = await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/invoices/search", new { }, OtherPublisher, SystemRole.Publisher));
        Assert.Equal(0, data.GetProperty("totalItems").GetInt64());
    }

    [Fact]
    public async Task FraudPermissionIntrospection_UsesHandlerAndRejectsRevokedTokens()
    {
        await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/auth/authorize", new { Permission = "fraud-rules.create" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/auth/authorize",
            new { Permission = "fraud-rules.create" }, permissions: ["fraud-rules.read"])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/v1/auth/authorize",
            new { Permission = "fraud-rules.read" }, Publisher, SystemRole.Publisher)).StatusCode);
        await Db.ExecuteCommandAsync("update users set token_version = token_version + 1 where id = @id", new { id = Admin });
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/v1/auth/authorize", new { Permission = "fraud-rules.read" })).StatusCode);
    }

    [Fact]
    public async Task ExportTasks_AreScopedToCreatorAndReportTaskType()
    {
        var id = Guid.NewGuid();
        await Db.ExecuteCommandAsync("""
            insert into async_tasks(id, task_type, status, payload_json, created_at, created_by)
            values (@id, 'report-export:publisher-earnings', 1, '{}', now(), @owner)
            """, new { id, owner = Publisher });
        await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{id}", user: Publisher, role: SystemRole.Publisher));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/reports/export-tasks/{id}", user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);
    }
}
