using S2S.Core.Model.Campaigns;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace Core.UnitTests;

public sealed class CampaignEntityTests
{
    [Theory]
    [InlineData(12.5, 1000, 125)]
    [InlineData(7.125, 1000, 71.25)]
    public void CalculateCommission_PercentPolicy_RoundsToCurrencyPrecision(decimal rate, decimal orderAmount, decimal expected)
    {
        var campaign = CreateCampaign(CommissionType.Percent, rate);

        var commission = campaign.CalculateCommission(orderAmount);

        Assert.Equal(expected, commission);
    }

    [Fact]
    public void CalculateCommission_FixedPolicy_ReturnsConfiguredAmount()
    {
        var campaign = CreateCampaign(CommissionType.FixedAmount, 50_000);

        Assert.Equal(50_000, campaign.CalculateCommission(1_000_000));
    }

    [Theory]
    [InlineData(CommissionType.Percent, 0, "invalid_commission")]
    [InlineData(CommissionType.Percent, 100.01, "invalid_commission_percent")]
    [InlineData(CommissionType.FixedAmount, -1, "invalid_commission")]
    public void ConfigureCommission_InvalidValue_RejectsPolicy(CommissionType commissionType, decimal value, string expectedCode)
    {
        var campaign = new CampaignEntity();

        var exception = Assert.Throws<DomainException>(() => campaign.ConfigureCommission(commissionType, value));

        Assert.Equal(expectedCode, exception.Code);
    }

    [Fact]
    public void TransitionTo_ExpiredCampaignCannotBeActivated()
    {
        var campaign = CreateCampaign(CommissionType.Percent, 10);
        campaign.EndDate = new DateOnly(2026, 1, 1);

        var exception = Assert.Throws<DomainException>(() => campaign.TransitionTo(CampaignStatus.Active, new DateOnly(2026, 1, 2)));

        Assert.Equal("campaign_expired", exception.Code);
    }

    [Fact]
    public void TransitionTo_EndedCampaignCannotBeReopened()
    {
        var campaign = CreateCampaign(CommissionType.Percent, 10);
        campaign.Status = CampaignStatus.Ended;

        var exception = Assert.Throws<DomainException>(() => campaign.TransitionTo(CampaignStatus.Active, DateOnly.FromDateTime(DateTime.UtcNow)));

        Assert.Equal("campaign_ended", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    private static CampaignEntity CreateCampaign(CommissionType commissionType, decimal commissionValue)
    {
        var campaign = new CampaignEntity();
        campaign.ConfigureCommission(commissionType, commissionValue);
        return campaign;
    }
}
