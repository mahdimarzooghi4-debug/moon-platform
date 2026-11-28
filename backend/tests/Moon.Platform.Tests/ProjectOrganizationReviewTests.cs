using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectOrganizationReviewTests : IAsyncLifetime
{
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("TEST_POSTGRES") ??
            "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only").Options);
    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db = Db();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task ReviewIsReadOnlyAndNeverTreatsLegacyOwnerOrMissingPaymentAsAssignmentPermission()
    {
        await using var db = Db();
        var house = new Organization { Name="Fixture house", Type="creative_house" };
        var owner = new Organization { Name="Fixture startup", Type="startup" };
        var org = new Organization { Name="Fixture organization", Type="supervisor" };
        var inactive = new Organization { Name="Inactive", Type="supervisor", Status="inactive" };
        var user = new AppUser { ExternalSubject="fixture-owner" };
        var member = new Membership { UserId=user.Id, OrganizationId=house.Id, RoleId=SystemRoles.ProductOwnerId };
        var project = new Project { OrganizationId=owner.Id, CreatedBySubject="fixture-startup" };
        var other = new Project { OrganizationId=owner.Id, CreatedBySubject="fixture-startup" };
        db.Organizations.AddRange(house,owner,org,inactive);
        db.Users.Add(user); db.Memberships.Add(member); db.Projects.AddRange(project,other);
        var version=new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Fixture reviewed",CreatedBySubject="fixture-startup",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);
        project.Status=ProjectStatuses.Submitted; project.SubmittedAtUtc=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        async Task<IResult> Read(Guid id, string role=SystemRoles.ProductOwner)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] {new Claim("sub",user.ExternalSubject),new Claim("roles",role)},"fixture"));
            var http = new DefaultHttpContext();
            var result = await ProjectOrganizationReviewEndpoints.ReadAsync(id,principal,http,db,CancellationToken.None);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            return result;
        }
        async Task<ProjectOrganizationReviewView> View(Guid id)
            => Assert.IsType<ProjectOrganizationReviewView>(((IValueHttpResult)await Read(id)).Value);
        var empty=await View(project.Id);
        Assert.Equal(owner.Id,empty.StartupOrganizationId);
        Assert.Equal(org.Id,Assert.Single(empty.Candidates).OrganizationId);
        Assert.False(empty.AssignmentEnabled);
        Assert.Null(empty.RecordedAssociation);
        Assert.Equal(new OrganizationReviewVersion(version.Id,1,true),empty.CurrentVersion);
        Assert.Contains("principal_authority_contract_pending",empty.AssignmentBlockers!);
        Assert.Contains("assignment_transition_contract_pending",empty.AssignmentBlockers!);
        Assert.Contains("historical_participation_assessment_pending",empty.AssignmentBlockers!);
        Assert.DoesNotContain("legacy_financial_evidence_present",empty.AssignmentBlockers!);
        Assert.False(empty.LegacyEvidence.HasPaymentRecords);
        var commitment=new FundingCommitment { ProjectId=project.Id, CommittedBySubject="fixture-contributor",
            AmountMinor=100, Currency="IRR", IdempotencyKey="fixture-commitment" };
        db.FundingCommitments.Add(commitment);
        await db.SaveChangesAsync();
        Assert.True((await View(project.Id)).LegacyEvidence.HasCommitments);
        var payment=new FundingPayment { CommitmentId=commitment.Id, InitiatedBySubject="fixture-contributor",
            AmountMinor=100,Currency="IRR",IdempotencyKey="fixture-payment",Status=PaymentStatuses.AwaitingVerification };
        db.FundingPayments.Add(payment);
        await db.SaveChangesAsync();
        var pending=await View(project.Id);
        Assert.True(pending.LegacyEvidence.HasPaymentRecords);
        Assert.False(pending.LegacyEvidence.HasVerifiedStateOrTimestamp);
        Assert.False(pending.AssignmentEnabled);
        payment.Status=PaymentStatuses.Verified;
        payment.VerifiedAtUtc=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var verified=await View(project.Id);
        Assert.True(verified.LegacyEvidence.HasVerifiedStateOrTimestamp);
        Assert.False(verified.LegacyEvidence.HasReconciledStateOrTimestamp);
        Assert.False(verified.AssignmentEnabled);
        Assert.Contains("legacy_financial_evidence_present",verified.AssignmentBlockers!);
        Assert.False((await View(other.Id)).LegacyEvidence.HasCommitments);
        Assert.Null((await View(other.Id)).RecordedAssociation);
        Assert.Empty(await db.ProjectReceivingOrganizations.ToListAsync());
        var recorded=new ProjectReceivingOrganization {ProjectId=project.Id,RegisteredOrganizationId=org.Id,
            ReviewedVersionNumber=1,SelectedBySubject=user.ExternalSubject,CorrelationId="fixture-recorded",SelectedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectReceivingOrganizations.Add(recorded);await db.SaveChangesAsync();
        var withAssociation=await View(project.Id);
        Assert.Equal(new RecordedReceivingOrganization(recorded.AssociationId,org.Id,1),withAssociation.RecordedAssociation);
        Assert.Contains("existing_immutable_association",withAssociation.AssignmentBlockers!);
        Assert.False(withAssociation.AssignmentEnabled);
        Assert.Null((await View(other.Id)).RecordedAssociation);
        Assert.Null((await View(other.Id)).CurrentVersion);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id,SystemRoles.SystemAdmin));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id,SystemRoles.Evaluator));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await Read(Guid.NewGuid()));
        member.IsActive=false;
        await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id));
        Assert.Equal(owner.Id,(await db.Projects.SingleAsync(x=>x.Id==project.Id)).OrganizationId);
    }
}
