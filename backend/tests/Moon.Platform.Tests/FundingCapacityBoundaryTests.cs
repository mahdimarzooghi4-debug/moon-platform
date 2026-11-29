using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class FundingCapacityBoundaryTests
{
    [Fact]
    public void CapacityUsesReconciledReceiptsAndPendingReservationsAndFailsClosed()
    {
        var s=new FundingCapacitySnapshot(1000,600,100,true,true,true);
        Assert.True(FundingCapacityBoundary.Check(s,300).Allowed);
        Assert.Equal(300L,FundingCapacityBoundary.Check(s,300).RemainingRial);
        Assert.Equal("funding_capacity_exceeded",FundingCapacityBoundary.Check(s,301).Code);
        Assert.Equal("funding_history_unverified",FundingCapacityBoundary.Check(s with {HistoryComplete=false},1).Code);
        Assert.Equal("funding_not_ready",FundingCapacityBoundary.Check(s with {PublicationConfirmed=false},1).Code);
        Assert.Equal("funding_not_ready",FundingCapacityBoundary.Check(s with {OfficialAccountReady=false},1).Code);
        Assert.Equal("invalid_funding_amount",FundingCapacityBoundary.Check(s,0).Code);
        Assert.Equal("funding_capacity_exceeded",FundingCapacityBoundary.Check(s with {PendingReservedRial=long.MaxValue},1).Code);
        var excess=FundingCapacityBoundary.Check(s with {VerifiedReconciledRial=1050},1);
        Assert.Equal("observed_excess_requires_refund",excess.Code);
        Assert.Equal(50L,excess.ObservedExcessRial);
    }
}
