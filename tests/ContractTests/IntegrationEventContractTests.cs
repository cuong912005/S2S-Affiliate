using System.Text.Json;
using S2S.Contracts.Events;
using S2S.SharedKernel.Enums;

namespace ContractTests;

public sealed class IntegrationEventContractTests
{
    [Fact]
    public void FraudEvaluatedEvent_UsesVersionedEnvelope()
    {
        var eventMessage = new FraudEvaluatedEvent("conversion", Guid.NewGuid(), FraudDecision.Valid, 0, [])
        {
            CorrelationId = "corr-123"
        };

        var json = JsonSerializer.Serialize(eventMessage, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"eventId\"", json);
        Assert.Contains("\"eventType\":\"FraudEvaluatedEvent\"", json);
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Contains("\"correlationId\":\"corr-123\"", json);
    }
}
