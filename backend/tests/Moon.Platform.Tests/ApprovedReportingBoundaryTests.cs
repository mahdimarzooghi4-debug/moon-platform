using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ApprovedReportingBoundaryTests
{
    [Fact]
    public void ReportRejectionCorrectionApprovalAndPublicationAreDistinctAndVersionBound()
    {
        var id=new ReportIdentity(Guid.NewGuid(),Guid.NewGuid(),new string('a',64),1);
        var report=Guid.NewGuid(); var digest=new string('b',64); var publicDigest=new string('c',64);
        ApprovedReportEvent E(int rev,Guid? prior,string kind,Guid r,string h,string? reason=null,string? pub=null)
            =>new(Guid.NewGuid(),id,rev,prior,kind,r,h,"fixture-actor","fixture-evidence",reason,pub);
        var submitted=E(1,null,"SUBMITTED",report,digest);
        var rejected=E(2,submitted.EventId,"REJECTED",report,digest,"Incomplete");
        var corrected=E(3,rejected.EventId,"SUBMITTED",Guid.NewGuid(),new string('d',64));
        var approved=E(4,corrected.EventId,"APPROVED",corrected.ReportId,corrected.ReportDigest,pub:publicDigest);
        var published=E(5,approved.EventId,"PUBLISHED",corrected.ReportId,corrected.ReportDigest,pub:publicDigest);
        Assert.Throws<InvalidOperationException>(()=>ApprovedReportingBoundary.Replay(id,[submitted,published]));
        Assert.Throws<InvalidOperationException>(()=>ApprovedReportingBoundary.Replay(id,[submitted,rejected,corrected with {ReportId=report}]));
        Assert.Throws<InvalidOperationException>(()=>ApprovedReportingBoundary.Replay(id,[submitted,rejected,corrected,approved with {ReportDigest=digest}]));
        Assert.Throws<InvalidOperationException>(()=>ApprovedReportingBoundary.Replay(id,[submitted,rejected,corrected,approved,published with {PublicDigest=digest}]));
        var state=ApprovedReportingBoundary.Replay(id,[submitted,rejected,corrected,approved]);
        Assert.Equal("APPROVED",state.State);
        Assert.Throws<InvalidOperationException>(()=>ReportNotificationBoundary.Recipients(state,[],true));
        var actual=ApprovedReportingBoundary.Replay(id,[submitted,rejected,corrected,approved,published]);
        var candidates=new[] {new ReportContributor(id.ProjectId,"actual",true),new(id.ProjectId,"actual",true),
            new(id.ProjectId,"pending",false),new(Guid.NewGuid(),"other",true)};
        Assert.Equal(new[]{"actual"},ReportNotificationBoundary.Recipients(actual,candidates,true));
        Assert.Throws<InvalidOperationException>(()=>ReportNotificationBoundary.Recipients(actual,candidates,false));
    }

    [Fact]
    public void PerformanceAndFinalReportRequireCompleteHumanReviewedEvidence()
    {
        var f=new StagePerformanceFacts(true,true,true,true,true,false,true);
        Assert.Null(StagePerformanceBoundary.Blocker(f));
        Assert.Equal("complete_performance_not_established",StagePerformanceBoundary.Blocker(f with {AllObligationsFulfilled=false}));
        Assert.Equal("aineh_approval_required",StagePerformanceBoundary.Blocker(f with {HumanApproval=false}));
        var final=new FinalReportFacts([1,2],[1,2],true,true,true,true,true,true,true,true,true,true,false);
        Assert.Null(OperationalCloseoutBoundary.Blocker(final));
        Assert.Equal("all_approved_stages_must_be_complete",OperationalCloseoutBoundary.Blocker(final with {CompletedStageSequences=[1]}));
        Assert.Equal("all_approved_stages_must_be_complete",OperationalCloseoutBoundary.Blocker(final with {CompletedStageSequences=[1,2,3]}));
        Assert.Equal("final_report_incomplete",OperationalCloseoutBoundary.Blocker(final with {SocialEffectsReviewed=false}));
        Assert.Equal("operational_closeout_unavailable",OperationalCloseoutBoundary.Blocker(final with {ProjectStopped=true}));
    }

    [Fact]
    public void FinancialSettlementIsIndependentAndRequiresBothAuthoritiesAndResolvedFunds()
    {
        var f=new FinancialSettlementFacts(true,true,true,true,true,true,true,true,true,true);
        Assert.Null(FinancialSettlementBoundary.Blocker(f));
        Assert.Equal("financial_obligations_unresolved",FinancialSettlementBoundary.Blocker(f with {ResidualFundsResolved=false}));
        Assert.Equal("financial_obligations_unresolved",FinancialSettlementBoundary.Blocker(f with {AdvancesResolved=false}));
        Assert.Equal("organization_settlement_approval_required",FinancialSettlementBoundary.Blocker(f with {OrganizationApprovedReport=false}));
        Assert.Equal("moon_settlement_verification_required",FinancialSettlementBoundary.Blocker(f with {MoonVerifiedReport=false}));
    }
}
