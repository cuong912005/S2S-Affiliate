using S2S.Fraud.Contracts.Evaluation;
using S2S.SharedKernel.Enums;

namespace Fraud.UnitTests;

public sealed class FraudContractTests
{
    [Fact]
    public void FraudRuleSnapshot_PreservesVersionedRuleInputs()
    {
        var rule = new FraudRuleSnapshot(
            Guid.NewGuid(),
            "High order amount",
            "amount_gt:50000000",
            "flag",
            60,
            FraudRuleStatus.Active,
            10);

        Assert.Equal(FraudRuleStatus.Active, rule.Status);
        Assert.Equal(60, rule.RiskScore);
        Assert.Equal("amount_gt:50000000", rule.ConditionExpression);
    }
}
