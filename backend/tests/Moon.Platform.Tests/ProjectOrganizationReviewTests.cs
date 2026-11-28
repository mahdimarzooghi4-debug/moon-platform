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
        Assert.NotNull(empty.SubmittedPlan);
        Assert.False(empty.SubmittedPlan!.StructurallyComplete);
        Assert.Empty(empty.SubmittedPlan.Sections);
        Assert.Null(empty.SubmittedPlan.PlanDigest);
        Assert.False(empty.DecisionAdmission!.ApprovalEnabled);
        Assert.Contains("complete_submitted_plan_not_available",empty.DecisionAdmission.Blockers);
        Assert.Contains("complete_submitted_plan_not_available",empty.AssignmentBlockers!);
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
        Assert.True(withAssociation.DecisionAdmission!.AssociationMatchesVersion);
        Assert.False(withAssociation.DecisionAdmission.ApprovalEnabled);
        Assert.False(withAssociation.DecisionAdmission.PublicationEnabled);
        Assert.Null((await View(other.Id)).RecordedAssociation);
        Assert.Null((await View(other.Id)).CurrentVersion);
        Assert.Null((await View(other.Id)).SubmittedPlan);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id,SystemRoles.SystemAdmin));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id,SystemRoles.Evaluator));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await Read(Guid.NewGuid()));
        member.IsActive=false;
        await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(project.Id));
        Assert.Equal(owner.Id,(await db.Projects.SingleAsync(x=>x.Id==project.Id)).OrganizationId);
    }
    [Fact]
    public async Task SubmittedPlanReviewIsVersionBoundAllowlistedAndNeverExposesDraftPlan()
    {
        await using var db=Db();
        var owner=new Organization {Name="Startup",Type="startup"};
        var house=new Organization {Name="Aineh",Type="creative_house"};
        var user=new AppUser {ExternalSubject="reviewer"};
        var project=new Project {OrganizationId=owner.Id,CreatedBySubject="startup",CurrentVersionNumber=2,
            Status=ProjectStatuses.Submitted,SubmittedAtUtc=DateTimeOffset.UtcNow};
        var draft=new Project {OrganizationId=owner.Id,CreatedBySubject="startup"};
        db.Organizations.AddRange(owner,house); db.Users.Add(user);
        db.Memberships.Add(new Membership {UserId=user.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        db.Projects.AddRange(project,draft);
        var json=System.Text.Json.JsonSerializer.Serialize(new {planSchemaVersion=1,privateSecret="never-return",
            steps=new Dictionary<string,Dictionary<string,string[]>>
            {
                ["1"]=new() {["عنوان پروژه"]=["Reviewed"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"],["unknown"]=["hidden"]},
                ["2"]=new() {["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["First","Second"],["تاریخ شروع"]=["A","B"],
                    ["تاریخ پایان"]=["C","D"],["خروجی قابل تحویل فاز"]=["Output A","Output B"],
                    ["شاخص فاز"]=["KPI A","KPI B"],["هدف و واحد شاخص فاز"]=["1 unit","2 units"],["روش سنجش فاز"]=["Method A","Method B"],
                    ["بودجه فاز (تومان)"]=["۱۰۰","۲۰۰"],["پرداخت فاز (تومان)"]=["100","200"],["زمان و شرایط پرداخت فاز"]=["Terms A","Terms B"]},
                ["3"]=new() {["بودجه کل پروژه (تومان)"]=["۳۰۰"],["شرایط پیش‌پرداخت پروژه"]=["ندارد"],
                    ["شرح هزینه"]=["First cost","Second cost"],["مرحله مرتبط"]=["","Second"],["مبلغ (تومان)"]=["100"]},
                ["4"]=new() {["نوع مستندات"]=["Evidence type"]}
            }});
        var old=new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Old",CreatedBySubject="startup",
            ProposalDataJson="{\"oldSecret\":\"old-private\"}",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        var current=new ProjectVersion {ProjectId=project.Id,VersionNumber=2,Title="Reviewed",CreatedBySubject="startup",
            ProposalDataJson=json,FundingTargetMinor=3000,FundingTargetCurrency="IRR",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.AddRange(old,current,new ProjectVersion {ProjectId=draft.Id,VersionNumber=1,Title="Draft",
            CreatedBySubject="startup",ProposalDataJson=json,FundingTargetMinor=3000,FundingTargetCurrency="IRR"});
        await db.SaveChangesAsync();
        var principal=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",user.ExternalSubject),
            new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
        async Task<ProjectOrganizationReviewView> View(Guid id) => Assert.IsType<ProjectOrganizationReviewView>(
            ((IValueHttpResult)await ProjectOrganizationReviewEndpoints.ReadAsync(id,principal,new DefaultHttpContext(),db,CancellationToken.None)).Value);
        var view=await View(project.Id);
        var plan=Assert.IsType<SubmittedPlanReview>(view.SubmittedPlan);
        Assert.True(plan.StructurallyComplete);
        Assert.Equal(current.Id,plan.VersionId);
        Assert.Equal(2,plan.VersionNumber);
        Assert.Equal(ProjectPlanFingerprint.Compute(current),plan.PlanDigest);
        Assert.Matches("^[0-9a-f]{64}$",plan.PlanDigest!);
        Assert.Equal("2000",plan.Stages![1].BudgetRial);
        Assert.Equal("2000",plan.Stages[1].ProposedPaymentRial);
        Assert.False(view.DecisionAdmission!.AssociationMatchesVersion);
        Assert.Contains("current_version_association_not_established",view.DecisionAdmission.Blockers);
        var phases=plan.Sections.Single(x=>x.Title=="راهکار و مراحل اجرا").Rows;
        Assert.Equal(2,phases.Count);
        Assert.Contains(phases[1].Fields,x=>x.Label=="خروجی قابل تحویل فاز"&&x.Value=="Output B");
        Assert.Contains(phases[1].Fields,x=>x.Label=="پرداخت فاز (تومان)"&&x.Value=="200");
        var costs=plan.Sections.Single(x=>x.Title=="ردیف‌های هزینه ثبت‌شده").Rows;
        Assert.Null(costs[0].Fields.Single(x=>x.Label=="مرحله مرتبط").Value);
        Assert.Null(costs[1].Fields.Single(x=>x.Label=="مبلغ (تومان)").Value);
        var serialized=System.Text.Json.JsonSerializer.Serialize(plan);
        Assert.DoesNotContain("never-return",serialized);
        Assert.DoesNotContain("old-private",serialized);
        Assert.DoesNotContain("hidden",serialized);
        Assert.False(view.AssignmentEnabled);
        Assert.DoesNotContain("complete_submitted_plan_not_available",view.AssignmentBlockers!);
        Assert.Null((await View(draft.Id)).SubmittedPlan);
        Assert.Empty(await db.AuditEvents.ToListAsync());
        Assert.Contains("submission_audit_missing",view.AssignmentBlockers!);
        Assert.Contains("submission_audit_missing",view.DecisionAdmission.Blockers);
        // Test fixture only: record the exact submitted identity via the existing audit writer.
        var writer = new Moon.Platform.Api.Common.Auditing.AuditWriter(db);
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            VersionId = current.Id, CurrentVersionNumber = current.VersionNumber,
            IsLocked = true, Status = ProjectStatuses.Submitted, PlanDigest = plan.PlanDigest
        });
        await writer.AppendAsync(new("startup","project.submitted","project",project.Id.ToString(),
            "test-evidence",owner.Id.ToString(),project.Id.ToString(),AfterJson:payload));
        var matched = await View(project.Id);
        Assert.DoesNotContain("submission_audit_missing",matched.DecisionAdmission!.Blockers);
        Assert.DoesNotContain("submission_audit_mismatch",matched.DecisionAdmission.Blockers);
        Assert.False(matched.DecisionAdmission.ApprovalEnabled);
        Assert.False(matched.AssignmentEnabled);
        await writer.AppendAsync(new("startup","project.submitted","project",project.Id.ToString(),
            "test-duplicate",owner.Id.ToString(),project.Id.ToString(),AfterJson:payload));
        var ambiguous = await View(project.Id);
        Assert.Contains("submission_audit_ambiguous",ambiguous.DecisionAdmission!.Blockers);
        Assert.Contains("submission_audit_ambiguous",ambiguous.AssignmentBlockers!);
        Assert.False(ambiguous.DecisionAdmission.PublicationEnabled);
    }

}
