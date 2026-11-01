using S2S.Contracts.Postbacks;
using S2S.Core.Business.Integrations;
using S2S.Core.Business.Postbacks;
using S2S.Core.Model.Campaigns;
using S2S.Security.Signatures;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace Core.IntegrationTests;

public sealed class F3PostbackProtocolTests
{
    private static PostbackConversionRequest Request => new("click-1", "order-1", 123.45m, "vnd", "SUCCESS", DateTime.UtcNow, "", 1793491200, null);

    [Fact]
    public void CanonicalPayload_PreservesLegacyAndExtendedVectors()
    {
        Assert.Equal("click-1|order-1|123.45|VND|success|1793491200", LegacyPostbackProtocol.BuildSignaturePayload(Request));
        var extended = Request with { Items = [new(null, "sku", "item", "category", 2, 10.50m, 1.25m, "vnd")] };
        Assert.Equal("click-1|order-1|123.45|VND|success|1793491200|||||1||,sku,item,category,2,10.5,1.25,VND", LegacyPostbackProtocol.BuildSignaturePayload(extended));
        var signed = Request with { Signature = new HmacSignatureService().Sign(LegacyPostbackProtocol.BuildSignaturePayload(Request), "test-secret") };
        LegacyPostbackProtocol.ValidateSignature("test-secret", signed, new HmacSignatureService());
        Assert.Equal("invalid_signature", Assert.Throws<DomainException>(() => LegacyPostbackProtocol.ValidateSignature("other-secret", signed, new HmacSignatureService())).Code);
    }

    [Fact]
    public void LegacyTimestamp_HasExactlyFiveMinuteBoundary_AndNoNewConvertedAtPolicy()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1793491200);
        LegacyPostbackProtocol.ValidateTimestamp(now.ToUnixTimeSeconds() - 300, now);
        LegacyPostbackProtocol.ValidateTimestamp(now.ToUnixTimeSeconds() + 300, now);
        Assert.Equal("invalid_timestamp", Assert.Throws<DomainException>(() => LegacyPostbackProtocol.ValidateTimestamp(now.ToUnixTimeSeconds() - 301, now)).Code);
        Assert.Equal("invalid_timestamp", Assert.Throws<DomainException>(() => LegacyPostbackProtocol.ValidateTimestamp(long.MaxValue, now)).Code);
        var campaign = new CampaignEntity { CommissionType = CommissionType.Percent, CommissionValue = 12.5m };
        Assert.Equal(15.43m, LegacyPostbackProtocol.ValidateAndCalculate(campaign, Request with { ConvertedAt = DateTime.UtcNow.AddYears(-1) }));
    }

    [Fact]
    public void PublicAttemptRecord_HashesOrderAndUnsafeCorrelation_WithoutPayload()
    {
        var attempt = PostbackAttemptWriter.Create(Guid.NewGuid(), null, "accepted", true, "private user@example.invalid", "private-order", 20);
        Assert.Equal(64, attempt.CorrelationId.Length); Assert.Equal(64, attempt.OrderReference!.Length);
        Assert.DoesNotContain("private", attempt.CorrelationId); Assert.DoesNotContain("private", attempt.OrderReference);
        Assert.Equal("safe-correlation-1", PostbackAttemptWriter.SafeCorrelation("safe-correlation-1"));
    }
}
