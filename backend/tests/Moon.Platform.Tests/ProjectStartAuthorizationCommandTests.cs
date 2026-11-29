using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectStartAuthorizationCommandTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync()
    {
        await using var db=Db();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db=Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }
    private sealed class FixtureAdmission(ProjectStartProof? proof) : IProjectStartAdmission
    {
        public Task<ProjectStartProof?> VerifyAsync(ClaimsPrincipal caller,ProjectStartAuthorizationCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(proof);
    }

    [Fact]
    public async Task LegacyPublicationCannotStartWithoutVerifiedClosure()
    {
        await using var db=Db();
        var owner=new Organization {Name="Startup fixture",Type="startup"};
        var house=new Organization {Name="Aineh fixture",Type="creative_house"};
        var recipient=new Organization {Name="Recipient fixture",Type="supervisor"};
        var reviewer=new AppUser {ExternalSubject="fixture-reviewer"};
        db.Organizations.AddRange(owner,house,recipient);
        db.Users.Add(reviewer);
        db.Memberships.Add(new Membership {UserId=reviewer.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        var project=new Project {OrganizationId=owner.Id,CreatedBySubject="fixture-startup",Status=ProjectStatuses.Published,
            SubmittedAtUtc=DateTimeOffset.UtcNow,ApprovedAtUtc=DateTimeOffset.UtcNow,PublishedAtUtc=DateTimeOffset.UtcNow,
            PublishedBySubject=reviewer.ExternalSubject};
        db.Projects.Add(project);
        var json=JsonSerializer.Serialize(new {planSchemaVersion=1,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new() {["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new() {["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["Stage"],["تاریخ شروع"]=["1"],
                ["تاریخ پایان"]=["30"],["خروجی قابل تحویل فاز"]=["Output"],["شاخص فاز"]=["KPI"],
                ["هدف و واحد شاخص فاز"]=["1 unit"],["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=["100"],
                ["پرداخت فاز (تومان)"]=["100"],["زمان و شرایط پرداخت فاز"]=["Terms"]},
            ["3"]=new() {["بودجه کل پروژه (تومان)"]=["100"],["شرایط پیش‌پرداخت پروژه"]=["ندارد"]}
        }});
        var version=new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Fixture",CreatedBySubject="fixture-startup",
            ProposalDataJson=json,FundingTargetMinor=1000,FundingTargetCurrency="IRR",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);
        await db.SaveChangesAsync();
        await db.Entry(version).ReloadAsync();
        var association=new ProjectReceivingOrganization {ProjectId=project.Id,RegisteredOrganizationId=recipient.Id,
            ReviewedVersionNumber=1,SelectedBySubject=reviewer.ExternalSubject,CorrelationId="fixture-association"};
        db.ProjectReceivingOrganizations.Add(association);
        await db.SaveChangesAsync();
        var digest=ProjectPlanFingerprint.Compute(version);
        var facts=new ExecutionStartFacts(1000,1000,true,true,true,true,false,false,true,true,true);
        var proof=new ProjectStartProof(reviewer.ExternalSubject,"fixture-only-funding-evidence",version.Id,digest,
            association.AssociationId,recipient.Id,facts,[new(1,1,30)]);
        var command=new ProjectStartAuthorizationCommand(project.Id,version.Id,digest,association.AssociationId,
            new DateOnly(2028,1,1),Guid.NewGuid());
        async Task<ProjectStartAuthorizationResult> Run(ProjectStartAuthorizationCommand input,ProjectStartProof? evidence,
            string role=SystemRoles.ProductOwner)
        {
            await using var writer=Db();
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),new Claim("roles",role)],"fixture"));
            return await new ProjectStartAuthorizationCommands(writer,new FixtureAdmission(evidence)).ExecuteAsync(caller,input);
        }
        Assert.Equal("aineh_authority_required",(await Run(command,proof)).Code);
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,reviewer);
        Assert.Equal("aineh_authority_required",(await Run(command,proof,SystemRoles.SystemAdmin)).Code);
        Assert.Equal("start_evidence_not_verified",(await Run(command,null)).Code);
        Assert.Equal("project_version_changed",(await Run(command with {ExpectedVersionId=Guid.NewGuid()},proof)).Code);
        Assert.Equal("current_association_not_verified",(await Run(command,proof with {AssociationId=Guid.NewGuid()})).Code);
        Assert.Equal("funding_history_unresolved",(await Run(command,proof with {Funding=facts with {PendingResolved=false}})).Code);
        Assert.Equal("approved_relative_stages_required",(await Run(command,proof with {ApprovedRelativeStages=[]})).Code);
        Assert.Equal("approved_relative_stages_changed",(await Run(command,proof with {ApprovedRelativeStages=[new(1,2,30)]})).Code);
        Assert.Equal("approved_relative_stages_changed",(await Run(command,proof with {ApprovedRelativeStages=[new(1,1,31)]})).Code);
        Assert.Equal("approved_relative_stages_changed",(await Run(command,proof with {ApprovedRelativeStages=[new(2,1,30)]})).Code);
        await using (var actual=Db())
        {
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
                new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
            var result=await new ProjectStartAuthorizationCommands(actual,new RecordedFundingStartAdmission())
                .ExecuteAsync(caller,command);
            Assert.Equal("start_evidence_not_verified",result.Code);
        }
        Assert.Empty(await db.AuditEvents.ToListAsync());
        var results=await Task.WhenAll(Run(command,proof),Run(command with {CommandId=Guid.NewGuid()},proof));
        Assert.All(results,x=>Assert.Equal("funding_closure_unverified",x.Code));
        Assert.Empty(await db.AuditEvents.ToListAsync());
        Assert.Empty(await db.Set<ExecutionStage>().ToListAsync());
        Assert.Empty(await db.FundingPayments.ToListAsync());
        Assert.Equal(ProjectStatuses.Published,(await db.Projects.AsNoTracking().SingleAsync()).Status);
    }
}
