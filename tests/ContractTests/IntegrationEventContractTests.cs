using System.Text.Json;
using S2S.Contracts.Events;
using S2S.SharedKernel.Enums;
using S2S.Contracts.Notifications;

namespace ContractTests;

public sealed class IntegrationEventContractTests
{
    [Fact]
    public void NotificationRequestedV1_CarriesStableRecipientAndTemplateContract()
    {
        var recipient = Guid.NewGuid();
        var message = new NotificationRequestedV1(
            Guid.NewGuid(), "conversion:1:approved", "conversion.approved", "conversion", "info",
            [recipient], "conversion.changed", new Dictionary<string, string?> { ["orderId"] = "ORD-1" },
            "/conversions", "conversion", Guid.NewGuid(), DateTime.UtcNow, "corr-1");

        var json = JsonSerializer.Serialize(message, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"idempotencyKey\":\"conversion:1:approved\"", json);
        Assert.Contains($"\"recipientUserIds\":[\"{recipient}\"]", json);
        Assert.Contains("\"templateCode\":\"conversion.changed\"", json);
    }

    [Fact]
    public void FraudEvaluatedEvent_UsesVersionedEnvelope()
    {
        var evaluationId = Guid.NewGuid();
        var eventMessage = new FraudEvaluatedEvent(
            "Conversion", Guid.NewGuid(), FraudDecision.Valid, 12.5m, [],
            evaluationId, ["rule:test:v1"], 12.5m, null, "rule:test:v1", null,
            "fraud_features_v1", DateTime.UtcNow)
        {
            CorrelationId = "corr-123",
            SchemaVersion = 2
        };

        var json = JsonSerializer.Serialize(eventMessage, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"eventId\"", json);
        Assert.Contains("\"eventType\":\"FraudEvaluatedEvent\"", json);
        Assert.Contains("\"schemaVersion\":2", json);
        Assert.Contains("\"correlationId\":\"corr-123\"", json);
        Assert.Contains($"\"evaluationId\":\"{evaluationId}\"", json);
        Assert.Contains("\"decision\":\"Valid\"", json);
    }

    [Fact]
    public void ConversionChangedEvent_CarriesAmountsStatusAndIdempotencyKey()
    {
        var eventId = Guid.NewGuid();
        var message = new ConversionChangedEvent(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ORD-123", "refund",
            ConversionStatus.Approved, ConversionStatus.PartiallyRefunded,
            1_000_000m, 700_000m, 100_000m, 70_000m, 300_000m, "VND",
            "Customer returned part of the order", Guid.NewGuid(), DateTime.UtcNow)
        {
            EventId = eventId
        };

        var json = JsonSerializer.Serialize(message, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains($"\"eventId\":\"{eventId}\"", json);
        Assert.Contains("\"status\":\"PartiallyRefunded\"", json);
        Assert.Contains("\"orderAmount\":700000", json);
        Assert.Contains("\"commissionAmount\":70000", json);
        Assert.Contains("\"refundedAmount\":300000", json);
    }
}
