using S2S.Core.Model.Conversions;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace Core.UnitTests;

public sealed class ConversionEntityTests
{
    [Theory]
    [InlineData(ConversionStatus.Approved)]
    [InlineData(ConversionStatus.Rejected)]
    [InlineData(ConversionStatus.Fraud)]
    [InlineData(ConversionStatus.Cancelled)]
    public void Pending_AllowsReviewTransitions(ConversionStatus target)
    {
        var conversion = CreateConversion(ConversionStatus.Pending);

        conversion.TransitionTo(target);

        Assert.Equal(target, conversion.Status);
    }

    [Fact]
    public void Approved_FullRefundZerosSaleAndCommission()
    {
        var conversion = CreateConversion(ConversionStatus.Approved);

        conversion.Refund(1_000_000m);

        Assert.Equal(ConversionStatus.Refunded, conversion.Status);
        Assert.Equal(0, conversion.OrderAmount);
        Assert.Equal(0, conversion.CommissionAmount);
        Assert.Equal(1_000_000m, conversion.RefundedAmount);
    }

    [Fact]
    public void Approved_PartialRefundAdjustsCommissionProportionally()
    {
        var conversion = CreateConversion(ConversionStatus.Approved);

        conversion.Refund(300_000m);

        Assert.Equal(ConversionStatus.PartiallyRefunded, conversion.Status);
        Assert.Equal(700_000m, conversion.OrderAmount);
        Assert.Equal(70_000m, conversion.CommissionAmount);
        Assert.Equal(300_000m, conversion.RefundedAmount);
    }

    [Fact]
    public void PartiallyRefunded_AllowsAnotherRefund()
    {
        var conversion = CreateConversion(ConversionStatus.Approved);
        conversion.Refund(300_000m);

        conversion.Refund(700_000m);

        Assert.Equal(ConversionStatus.Refunded, conversion.Status);
        Assert.Equal(1_000_000m, conversion.RefundedAmount);
    }

    [Theory]
    [InlineData(ConversionStatus.Rejected)]
    [InlineData(ConversionStatus.Fraud)]
    [InlineData(ConversionStatus.Cancelled)]
    [InlineData(ConversionStatus.Refunded)]
    [InlineData(ConversionStatus.Paid)]
    public void TerminalStatuses_RejectFurtherTransitions(ConversionStatus status)
    {
        var conversion = CreateConversion(status);

        var exception = Assert.Throws<DomainException>(() => conversion.TransitionTo(ConversionStatus.Approved));

        Assert.Equal("invalid_conversion_transition", exception.Code);
    }

    [Fact]
    public void Pending_AllowsIndependentSaleAndRevenueAdjustments()
    {
        var conversion = CreateConversion(ConversionStatus.Pending);

        conversion.AdjustSaleAmount(900_000m);
        conversion.AdjustRevenue(85_000m);

        Assert.Equal(900_000m, conversion.OrderAmount);
        Assert.Equal(85_000m, conversion.CommissionAmount);
    }

    private static ConversionEntity CreateConversion(ConversionStatus status) => new()
    {
        Id = Guid.NewGuid(),
        CampaignId = Guid.NewGuid(),
        OrderId = "ORD-123",
        OrderAmount = 1_000_000m,
        CommissionAmount = 100_000m,
        Currency = "VND",
        Status = status,
        ConvertedAt = DateTime.UtcNow
    };
}
