using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;

namespace Core.UnitTests;

public sealed class F456PermissionBoundaryTests
{
    [Fact]
    public void PublisherCanDiscussOwnCaseWithoutChangingConversionOrResolvingReview()
    {
        var permissions = RolePermissionMap.ForRole(SystemRole.Publisher);
        Assert.Contains(Permissions.Disputes.Create, permissions);
        Assert.Contains(Permissions.Disputes.ReadOwn, permissions);
        Assert.Contains(Permissions.Disputes.Respond, permissions);
        Assert.DoesNotContain(Permissions.Disputes.Resolve, permissions);
        Assert.DoesNotContain(Permissions.Conversions.Reopen, permissions);
        Assert.DoesNotContain(Permissions.Reconciliations.Resolve, permissions);
        Assert.DoesNotContain(Permissions.FraudReviews.Resolve, permissions);
        Assert.DoesNotContain(Permissions.Reports.Admin, permissions);
    }

    [Fact]
    public void AdvertiserCanResolveReconciliationAndRespondWithoutReopeningConversions()
    {
        var permissions = RolePermissionMap.ForRole(SystemRole.Advertiser);
        Assert.Contains(Permissions.Reconciliations.Resolve, permissions);
        Assert.Contains(Permissions.Conversions.Approve, permissions);
        Assert.Contains(Permissions.Conversions.Adjust, permissions);
        Assert.Contains(Permissions.Disputes.Respond, permissions);
        Assert.DoesNotContain(Permissions.Disputes.Resolve, permissions);
        Assert.DoesNotContain(Permissions.Conversions.Reopen, permissions);
        Assert.DoesNotContain(Permissions.FraudReviews.Resolve, permissions);
        Assert.DoesNotContain(Permissions.Reports.Admin, permissions);
    }

    [Fact]
    public void AdminReviewResolutionDoesNotGrantCampaignCommissionConfiguration()
    {
        var permissions = RolePermissionMap.ForRole(SystemRole.Admin);
        Assert.Contains(Permissions.Disputes.Resolve, permissions);
        Assert.Contains(Permissions.Conversions.Reopen, permissions);
        Assert.Contains(Permissions.FraudReviews.Resolve, permissions);
        Assert.DoesNotContain(Permissions.Campaigns.ConfigureCommission, permissions);
        Assert.DoesNotContain(Permissions.Campaigns.Create, permissions);
    }

    [Fact]
    public void ReopenedConversionIsSubscribedByExistingChangedProjectionWorker()
    {
        Assert.Contains(KafkaTopics.ConversionReopened, KafkaTopics.ConversionChanged);
        Assert.Equal(KafkaTopics.ConversionChanged.Count, KafkaTopics.ConversionChanged.Distinct().Count());
    }
}
