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
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    public void ActionUrl_RejectsExternalUrl(string url)
    {
        Assert.Throws<ArgumentException>(() => NotificationTemplateRenderer.ValidateActionUrl(url));
    }
}
