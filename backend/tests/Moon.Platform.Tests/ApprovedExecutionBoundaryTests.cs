using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ApprovedExecutionBoundaryTests
{
    [Fact]
    public void RelativeScheduleUsesApprovedCalendarDayOffsetsAndPreservesParallelStages()
    {
        var start = new DateOnly(2028,2,28);
        var stages = ApprovedExecutionSchedule.Build(start,[new(1,1,2),new(2,2,4)]);
        Assert.Equal(start,stages[0].StartDate);
        Assert.Equal(new DateOnly(2028,2,29),stages[0].EndDate);
        Assert.Equal(new DateOnly(2028,3,2),stages[1].EndDate);
        Assert.False(ApprovedExecutionSchedule.IsDelayed(stages[0],new(2028,2,29),null));
        Assert.True(ApprovedExecutionSchedule.IsDelayed(stages[0],new(2028,3,1),null));
        Assert.False(ApprovedExecutionSchedule.IsDelayed(stages[0],new(2028,3,4),new DateOnly(2028,2,29)));
        Assert.Throws<InvalidOperationException>(()=>ApprovedExecutionSchedule.Build(start,[new(2,1,2)]));
        Assert.Throws<InvalidOperationException>(()=>ApprovedExecutionSchedule.Build(start,[new(1,0,2)]));
        Assert.Throws<InvalidOperationException>(()=>ApprovedExecutionSchedule.Build(start,[new(1,4,3)]));
        Assert.Throws<ArgumentOutOfRangeException>(()=>ApprovedExecutionSchedule.Build(DateOnly.MaxValue,[new(1,1,2)]));
    }

    private static ProposedStageTerms Stage(int sequence, string first, string last) =>
        new(sequence,"Stage",first,last,"Output","KPI","Target","Method","100","100","Terms");

    [Fact]
    public void RelativeTermsAreReadFromExactApprovedStageRows()
    {
        var terms=ApprovedExecutionSchedule.ReadApprovedTerms([Stage(1,"۱","۳۰"),Stage(2,"٢","31")]);
        Assert.Equal(new[]{new RelativeStageTerm(1,1,30),new RelativeStageTerm(2,2,31)},terms);
        Assert.Null(ApprovedExecutionSchedule.ReadApprovedTerms([]));
        Assert.Null(ApprovedExecutionSchedule.ReadApprovedTerms([Stage(2,"1","30")]));
        Assert.Null(ApprovedExecutionSchedule.ReadApprovedTerms([Stage(1,"30","1")]));
    }

    [Theory]
    [InlineData("1405/09/01")]
    [InlineData("2028-01-01")]
    [InlineData("next month")]
    [InlineData("1.5")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1 day")]
    [InlineData("2147483648")]
    [InlineData("")]
    public void AmbiguousOrInvalidDayTermsAreNeverInferred(string value)
    {
        Assert.Null(ApprovedExecutionSchedule.ReadApprovedTerms([Stage(1,value,"30")]));
        Assert.Null(ApprovedExecutionSchedule.ReadApprovedTerms([Stage(1,"1",value)]));
    }

    [Fact]
    public void FullFundingOrApprovedShortfallRedesignDoesNotPermitUnresolvedHistory()
    {
        var facts = new ExecutionStartFacts(1000,1000,true,true,true,true,false,false,true,true,true);
        Assert.Null(ExecutionStartBoundary.Blocker(facts));
        Assert.Equal("funding_history_unresolved",ExecutionStartBoundary.Blocker(facts with {PendingResolved=false}));
        Assert.Equal("funding_not_closed",ExecutionStartBoundary.Blocker(facts with {FundingClosed=false}));
        Assert.Equal("approved_budget_funding_mismatch",ExecutionStartBoundary.Blocker(facts with {VerifiedReconciledRial=600}));
        var shortfall=facts with {ApprovedBudgetRial=600,VerifiedReconciledRial=600,ShortfallRedesignRequired=true};
        Assert.Equal("shortfall_redesign_approval_required",ExecutionStartBoundary.Blocker(shortfall));
        Assert.Null(ExecutionStartBoundary.Blocker(shortfall with {ShortfallRedesignApproved=true}));
        Assert.Equal("positive_funded_plan_required",ExecutionStartBoundary.Blocker(facts with {ApprovedBudgetRial=0,VerifiedReconciledRial=0}));
        Assert.Equal("funding_history_unresolved",ExecutionStartBoundary.Blocker(facts with {ExcessResolved=false}));
    }

    [Fact]
    public void AdvanceRequiresExactTermsExplicitAuthorizationAndAvailableFunds()
    {
        var facts = new AdvanceAuthorizationFacts(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),null,
            200,50,1000,400,120,true,true,true,true,true,false);
        Assert.Null(AdvanceAuthorizationBoundary.Blocker(facts,120));
        Assert.Equal("advance_capacity_exceeded",AdvanceAuthorizationBoundary.Blocker(facts,121));
        Assert.Equal("formal_start_required",AdvanceAuthorizationBoundary.Blocker(facts with {StartAuthorized=false},1));
        Assert.Equal("advance_authorization_required",AdvanceAuthorizationBoundary.Blocker(facts with {AinehAuthorized=false},1));
        Assert.Equal("advance_authorization_required",AdvanceAuthorizationBoundary.Blocker(facts with {ConditionsVerified=false},1));
        Assert.Equal("advance_unavailable",AdvanceAuthorizationBoundary.Blocker(facts with {Stopped=true},1));
        Assert.Equal("advance_history_inconsistent",AdvanceAuthorizationBoundary.Blocker(facts with {PreviouslyAuthorizedForTermRial=201},1));
        Assert.Equal("advance_capacity_exceeded",AdvanceAuthorizationBoundary.Blocker(facts with {TotalAllocatedProjectRial=1000},1));
        Assert.Equal("invalid_advance_facts",AdvanceAuthorizationBoundary.Blocker(facts,0));
    }
}
