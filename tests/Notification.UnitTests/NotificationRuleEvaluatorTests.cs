using S2S.Contracts.Notifications;
using S2S.Notification.Api.Models;
using S2S.Notification.Api.Rules;

namespace Notification.UnitTests;

public sealed class NotificationRuleEvaluatorTests
{
    private readonly NotificationRuleEvaluator _evaluator = new(new NotificationRuleCatalog());

    [Fact]
    public void DisabledInbox_FiltersNotification()
    {
        var decision = _evaluator.Evaluate(Request(), Rule(inAppEnabled: false));

        Assert.False(decision.Persist);
        Assert.Equal("in_app_disabled", decision.FilterReason);
    }

    [Fact]
    public void DisabledRealtime_StillPersistsNotification()
    {
        var decision = _evaluator.Evaluate(Request(), Rule(realtimeEnabled: false));

        Assert.True(decision.Persist);
        Assert.False(decision.Realtime);
    }

    [Fact]
    public void SeverityBelowMinimum_IsFiltered()
    {
        var decision = _evaluator.Evaluate(Request(severity: "info"), Rule(minimumSeverity: "warning"));

        Assert.False(decision.Persist);
        Assert.Equal("below_minimum_severity", decision.FilterReason);
    }

    [Theory]
    [InlineData("999999", false)]
    [InlineData("1000000", true)]
    [InlineData("1500000", true)]
    public void MinimumOrderAmount_IncludesBoundary(string orderAmount, bool expected)
    {
        var decision = _evaluator.Evaluate(
            Request(orderAmount: orderAmount),
            Rule(conditionsJson: "{\"minOrderAmount\":1000000}"));

        Assert.Equal(expected, decision.Persist);
    }

    [Fact]
    public void MandatoryNotification_IgnoresDisabledRule()
    {
        var decision = _evaluator.Evaluate(Request(mandatory: true), Rule(inAppEnabled: false, realtimeEnabled: false));

        Assert.True(decision.Persist);
        Assert.True(decision.Realtime);
    }

    private static NotificationRequestedV1 Request(
        string severity = "info",
        string orderAmount = "1000000",
        bool mandatory = false) => new(
        Guid.NewGuid(), "key", "conversion.approve", "conversion", severity,
        [Guid.NewGuid()], "conversion.changed",
        new Dictionary<string, string?> { ["orderAmount"] = orderAmount },
        "/conversions", "conversion", Guid.NewGuid(), DateTime.UtcNow, "corr", mandatory);

    private static StoredNotificationRule Rule(
        bool inAppEnabled = true,
        bool realtimeEnabled = true,
        string minimumSeverity = "info",
        string conditionsJson = "{}") => new(
        Guid.NewGuid(), Guid.NewGuid(), "category", "conversion", inAppEnabled,
        realtimeEnabled, minimumSeverity, conditionsJson, DateTime.UtcNow, null);
}
