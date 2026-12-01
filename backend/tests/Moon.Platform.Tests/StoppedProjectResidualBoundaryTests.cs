using System.Numerics;
using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class StoppedProjectResidualBoundaryTests
{
    [Fact]
    public void ExactSharesConserveFundsWithoutInventedRounding()
    {
        var s=new ResidualShareSnapshot(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"fixture",1000,400,true,true,
            [new("a",100),new("b",900)]);
        var shares=ResidualShareBoundary.Calculate(s);
        Assert.Equal(40L,shares[0].WholeRial);
        Assert.Equal(360L,shares[1].WholeRial);
        var fractions=ResidualShareBoundary.Calculate(s with {TotalRaisedRial=3,DistributableRial=1,
            Contributors=[new("a",1),new("b",2)]});
        Assert.Null(fractions[0].WholeRial);
        Assert.Equal(BigInteger.One,fractions[0].Numerator);
        Assert.Equal(new BigInteger(3),fractions[0].Denominator);
        var huge=ResidualShareBoundary.Calculate(s with {TotalRaisedRial=long.MaxValue,DistributableRial=long.MaxValue,
            Contributors=[new("a",long.MaxValue)]});
        Assert.Equal(long.MaxValue,huge[0].WholeRial);
        Assert.Throws<InvalidOperationException>(()=>ResidualShareBoundary.Calculate(s with {HistoryComplete=false}));
        Assert.Throws<InvalidOperationException>(()=>ResidualShareBoundary.Calculate(s with {Contributors=[new("a",100)]}));
        Assert.Throws<InvalidOperationException>(()=>ResidualShareBoundary.Calculate(s with {Contributors=[new("a",100),new("a",900)]}));
        Assert.Throws<InvalidOperationException>(()=>ResidualShareBoundary.Calculate(s with {DistributableRial=1001}));
    }

    [Fact]
    public void InstructionsRequireEvidenceAndSameOrganizationAndLegalAuthority()
    {
        var deadline=new DateTimeOffset(2028,1,6,0,0,0,TimeSpan.Zero);
        var org=Guid.NewGuid();
        var f=new ResidualInstructionFacts(Guid.NewGuid(),org,"contributor","RETURN",40,true,true,true,true,
            deadline,deadline.AddDays(-1),false,true,false,false,null,null,null,false);
        Assert.Equal(5,ResidualInstructionBoundary.DecisionWindowDays);
        Assert.Null(ResidualInstructionBoundary.Blocker(f));
        Assert.Equal("exact_payable_share_required",ResidualInstructionBoundary.Blocker(f with {ExactPayableRial=null}));
        Assert.Equal("verified_notification_deadline_required",ResidualInstructionBoundary.Blocker(f with {NotificationVerified=false}));
        Assert.Equal("deadline_boundary_policy_required",ResidualInstructionBoundary.Blocker(f with {ObservedAtUtc=deadline}));
        Assert.Equal("instruction_already_recorded",ResidualInstructionBoundary.Blocker(f with {ExistingInstruction=true}));
        Assert.Equal("contributor_identity_required",ResidualInstructionBoundary.Blocker(f with {ContributorIdentityVerified=false}));
        Assert.Null(ResidualInstructionBoundary.Blocker(f with {Kind="DELEGATE_AINEH"}));
        var transfer=f with {Kind="TRANSFER",DestinationProjectId=Guid.NewGuid(),DestinationOrganizationId=org,
            DestinationRemainingCapacityRial=40,DestinationAdmissionVerified=true};
        Assert.Null(ResidualInstructionBoundary.Blocker(transfer));
        Assert.Equal("same_organization_destination_required",ResidualInstructionBoundary.Blocker(transfer with {DestinationOrganizationId=Guid.NewGuid()}));
        Assert.Equal("destination_capacity_not_verified",ResidualInstructionBoundary.Blocker(transfer with {DestinationRemainingCapacityRial=39}));
        Assert.Equal("verified_delegation_required",ResidualInstructionBoundary.DelegatedSelectionBlocker(transfer));
        Assert.Null(ResidualInstructionBoundary.DelegatedSelectionBlocker(transfer with {ExplicitAinehDelegation=true}));
        var discretion=f with {Kind="ORGANIZATION_DISCRETION",ObservedAtUtc=deadline.AddDays(1),ContributorIdentityVerified=false};
        Assert.Equal("organization_disposition_not_authorized",ResidualInstructionBoundary.Blocker(discretion));
        Assert.Equal("deadline_boundary_policy_required",ResidualInstructionBoundary.Blocker(discretion with {LegalDispositionVerified=true,ObservedAtUtc=deadline}));
        Assert.Null(ResidualInstructionBoundary.Blocker(discretion with {LegalDispositionVerified=true}));
        Assert.Equal("organization_disposition_not_authorized",ResidualInstructionBoundary.Blocker(discretion with
            {LegalDispositionVerified=true,ObservedAtUtc=deadline.AddDays(-1)}));
    }

    [Fact]
    public void TaxDispositionCannotBeInferredFromRefundOrTransferAlone()
    {
        var f=new CertificateDispositionFacts(true,true,true,true,true);
        Assert.Null(CertificateDispositionBoundary.Blocker(f));
        Assert.NotNull(CertificateDispositionBoundary.Blocker(f with {ApplicableTaxTreatmentVerified=false}));
        Assert.NotNull(CertificateDispositionBoundary.Blocker(f with {DuplicateIssuanceExcluded=false}));
    }
}
