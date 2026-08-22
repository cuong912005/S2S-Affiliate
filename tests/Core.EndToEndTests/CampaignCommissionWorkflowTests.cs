using S2S.Core.Model.Campaigns;
using S2S.SharedKernel.Enums;

namespace Core.EndToEndTests;

public sealed class CampaignCommissionWorkflowTests
{
    [Fact]
    [Trait("Category", "E2E")]
    public void ActiveCampaignCalculatesConversionCommission()
    {
        var campaign = new CampaignEntity
        {
            Status = CampaignStatus.Draft,
            StartDate = new DateOnly(2026, 8, 1),
            EndDate = new DateOnly(2026, 8, 31)
        };
        campaign.ConfigureCommission(CommissionType.Percent, 12.5m);

        campaign.TransitionTo(CampaignStatus.Active, new DateOnly(2026, 8, 22));
        var commission = campaign.CalculateCommission(1_250_000m);

        Assert.Equal(CampaignStatus.Active, campaign.Status);
        Assert.Equal(156_250m, commission);
    }
}
