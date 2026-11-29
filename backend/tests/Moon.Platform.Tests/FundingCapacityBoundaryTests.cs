using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class FundingCapacityBoundaryTests
{
    [Fact]
    public void CapacityUsesReconciledReceiptsAndPendingReservationsAndFailsClosed()
    {
        var s=new FundingCapacitySnapshot(1_000_000,600_000,100_000,true,true,true);
        Assert.True(FundingCapacityBoundary.Check(s,300_000).Allowed);
        Assert.Equal(300_000L,FundingCapacityBoundary.Check(s,300_000).RemainingRial);
        Assert.Equal("funding_capacity_exceeded",FundingCapacityBoundary.Check(s,350_000).Code);
        Assert.Equal("funding_history_unverified",FundingCapacityBoundary.Check(s with {HistoryComplete=false},100_000).Code);
        Assert.Equal("funding_not_ready",FundingCapacityBoundary.Check(s with {PublicationConfirmed=false},100_000).Code);
        Assert.Equal("funding_not_ready",FundingCapacityBoundary.Check(s with {OfficialAccountReady=false},100_000).Code);
        Assert.Equal("invalid_funding_amount",FundingCapacityBoundary.Check(s,0).Code);
        Assert.Equal("funding_capacity_exceeded",FundingCapacityBoundary.Check(s with {PendingReservedRial=long.MaxValue},100_000).Code);
        var excess=FundingCapacityBoundary.Check(s with {VerifiedReconciledRial=1_050_000},100_000);
        Assert.Equal("observed_excess_requires_refund",excess.Code);
        Assert.Equal(50_000L,excess.ObservedExcessRial);
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(7L)]
    [InlineData(99_999L)]
    [InlineData(100_001L)]
    [InlineData(123_457L)]
    [InlineData(999_999L)]
    public void PositiveRialContributionsHaveNoInventedMinimumOrIncrement(long amount)
    {
        var s=new FundingCapacitySnapshot(1_000_000,0,0,true,true,true);
        Assert.True(FundingCapacityBoundary.Check(s,amount).Allowed);
    }

    [Fact]
    public void OnlyNonPositiveAmountsAreRejectedAsInvalid()
    {
        var s=new FundingCapacitySnapshot(1_000_000,0,0,true,true,true);
        Assert.Equal("invalid_funding_amount",FundingCapacityBoundary.Check(s,0).Code);
        Assert.Equal("invalid_funding_amount",FundingCapacityBoundary.Check(s,-1).Code);
    }

}
