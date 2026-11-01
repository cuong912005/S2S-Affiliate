using System.Net;
using System.Net.Http.Json;
using S2S.Contracts.Postbacks;
using S2S.Core.Business.Postbacks;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class F123WorkflowTests : PartnerApiFixture
{
    [Fact]
    public async Task SuspendedPublisher_KeepsOldClickAttributionAndHistory_WhileOwnerSeesAttempt()
    {
        var settings = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/campaigns/{Campaign.Id}/participation",
            user: Advertiser, role: SystemRole.Advertiser));
        var configured = await DataAsync(await SendAsync(HttpMethod.Put, $"/api/v1/campaigns/{Campaign.Id}/participation",
            new { ParticipationMode = "ApprovalRequired", TermsContent = "Workflow test terms",
                RowVersion = settings.GetProperty("rowVersion").GetString(), IdempotencyKey = "workflow-configure" },
            Advertiser, SystemRole.Advertiser));
        var applied = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/applications",
            new { ChannelUrl = "https://publisher.invalid/channel", TrafficType = "Website",
                TermsVersion = configured.GetProperty("termsVersion").GetInt32(), IdempotencyKey = "workflow-apply" },
            Publisher, SystemRole.Publisher));
        var application = applied.GetProperty("application");
        var approved = await DataAsync(await SendAsync(HttpMethod.Post,
            $"/api/v1/campaign-applications/{application.GetProperty("id").GetGuid()}/approve",
            new { RowVersion = application.GetProperty("rowVersion").GetString(), IdempotencyKey = "workflow-approve" },
            Advertiser, SystemRole.Advertiser));

        var redirected = await SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true);
        Assert.Equal(HttpStatusCode.Redirect, redirected.StatusCode);
        var clickCode = Uri.UnescapeDataString(redirected.Headers.Location!.Query.TrimStart('?').Split('&')
            .Single(pair => pair.StartsWith("click_id=", StringComparison.Ordinal))[9..]);
        var membership = approved.GetProperty("membership");
        await DataAsync(await SendAsync(HttpMethod.Post,
            $"/api/v1/campaign-memberships/{membership.GetProperty("id").GetGuid()}/suspend",
            new { RowVersion = membership.GetProperty("rowVersion").GetString(), Reason = "Workflow suspension",
                IdempotencyKey = "workflow-suspend" }, Advertiser, SystemRole.Advertiser));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Get, $"/click/{Link.TrackingCode}", anonymous: true)).StatusCode);

        const string apiKey = "workflow-test-key", secret = "workflow-test-secret";
        await Db.ExecuteCommandAsync("update campaigns set postback_api_key_hash=@hash,postback_secret=@secret where id=@id",
            new { hash = LegacyPostbackProtocol.HashKey(apiKey), secret, Campaign.Id });
        var request = new PostbackConversionRequest(clickCode, "workflow-order", 100, "VND", "success",
            DateTime.UtcNow, "", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), null);
        request = request with { Signature = new HmacSignatureService().Sign(LegacyPostbackProtocol.BuildSignaturePayload(request), secret) };
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/postbacks/{Campaign.CampaignCode}")
            { Content = JsonContent.Create(request) };
        message.Headers.Add("X-Api-Key", apiKey);
        var accepted = await DataAsync(await Client.SendAsync(message));
        Assert.True(accepted.GetProperty("accepted").GetBoolean());
        var id = accepted.GetProperty("conversionId").GetGuid();

        var detail = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{id}",
            user: Publisher, role: SystemRole.Publisher));
        Assert.Equal("Pending", detail.GetProperty("earningsStage").GetString());
        var timeline = await DataAsync(await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{id}/timeline",
            user: Publisher, role: SystemRole.Publisher));
        Assert.False(timeline.GetProperty("isPartial").GetBoolean());
        Assert.Single(timeline.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/publisher/conversions/{id}",
            user: OtherPublisher, role: SystemRole.Publisher)).StatusCode);

        var attempts = await DataAsync(await SendAsync(HttpMethod.Post, $"/api/v1/campaigns/{Campaign.Id}/postback-attempts/search",
            new { }, Advertiser, SystemRole.Advertiser));
        var attempt = Assert.Single(attempts.GetProperty("items").EnumerateArray());
        Assert.Equal("Production", attempt.GetProperty("environment").GetString());
        Assert.True(attempt.GetProperty("accepted").GetBoolean());
        Assert.Equal(LegacyPostbackProtocol.HashKey(request.OrderId), attempt.GetProperty("orderReference").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post,
            $"/api/v1/campaigns/{Campaign.Id}/postback-attempts/search", new { }, OtherAdvertiser, SystemRole.Advertiser)).StatusCode);
    }
}
