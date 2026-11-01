using S2S.Contracts.Notifications;
using S2S.Notification.Api.Services;

namespace Notification.UnitTests;

public sealed class NotificationTemplateRendererTests
{
    [Fact]
    public void ConversionTemplate_RendersPlainText()
    {
        var renderer = new NotificationTemplateRenderer();
        var request = new NotificationRequestedV1(
            Guid.NewGuid(), "key", "conversion.approve", "conversion", "info",
            [Guid.NewGuid()], "conversion.changed",
            new Dictionary<string, string?> { ["orderId"] = "ORD-1", ["status"] = "Approved" },
            "/conversions", "conversion", Guid.NewGuid(), DateTime.UtcNow, null);

        var result = renderer.Render(request);

        Assert.Contains("ORD-1", result.Body);
        Assert.Contains("Approved", result.Body);
    }

    [Theory]
    [InlineData("campaign.application.approve", "chấp thuận")]
    [InlineData("campaign.membership.suspend", "tạm ngưng")]
    public void ParticipationTemplate_ExplainsTheCampaignDecision(string action, string expected)
    {
        var request = new NotificationRequestedV1(Guid.NewGuid(), "participation-test", action, "campaign", "info",
            [Guid.NewGuid()], "campaign.participation.changed",
            new Dictionary<string, string?> { ["campaignName"] = "Test campaign", ["action"] = action },
            "/campaigns", "campaign", Guid.NewGuid(), DateTime.UtcNow, null);
        var rendered = new NotificationTemplateRenderer().Render(request);
        Assert.Contains("Test campaign", rendered.Body);
        Assert.Contains(expected, rendered.Body);
    }

    [Theory]
    [InlineData("opened", "tiếp nhận")]
    [InlineData("message", "phản hồi")]
    [InlineData("escalate", "chuyển cấp")]
    [InlineData("resolve", "tình trạng áp dụng")]
    public void DisputeTemplateReportsCaseProgressSeparatelyFromFinancialApplication(string action, string expected)
    {
        var request = new NotificationRequestedV1(Guid.NewGuid(), "dispute-test", "dispute.changed", "dispute", "info",
            [Guid.NewGuid()], "dispute.changed",
            new Dictionary<string, string?> { ["disputeId"] = "CASE-1", ["status"] = "Resolved", ["action"] = action },
            "/disputes", "dispute", Guid.NewGuid(), DateTime.UtcNow, null);
        var rendered = new NotificationTemplateRenderer().Render(request);
        Assert.Contains("CASE-1", rendered.Body);
        Assert.Contains(expected, rendered.Body);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    public void ActionUrl_RejectsExternalUrl(string url)
    {
        Assert.Throws<ArgumentException>(() => NotificationTemplateRenderer.ValidateActionUrl(url));
    }
}
