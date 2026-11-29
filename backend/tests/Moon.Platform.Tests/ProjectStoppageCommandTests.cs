using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectStoppageCommandTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class FixtureAdmission(VerifiedStoppageProof? proof):IProjectStoppageAdmission
    {
        public Task<VerifiedStoppageProof?> VerifyAsync(ClaimsPrincipal caller,StopProjectCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult(proof);
    }

    private sealed class FixtureStartAdmission(ProjectStartProof proof):IProjectStartAdmission
    {
        public Task<ProjectStartProof?> VerifyAsync(ClaimsPrincipal caller,ProjectStartAuthorizationCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult<ProjectStartProof?>(proof);
    }
    private sealed class FixtureReportAdmission(VerifiedReportProof proof):IRecordedReportAdmission
    {
        public Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller,RecordReportCommand command,
            MoonDbContext db,CancellationToken ct)=>Task.FromResult<VerifiedReportProof?>(proof);
    }

    [Fact]
    public async Task StoppageRecordsOneTerminalDecisionAndPublicationIntentWithoutFinancialEffects()
    {
        await using var db=Db();
        var owner=new Organization{Name="Startup fixture",Type="startup"};
        var house=new Organization{Name="Aineh fixture",Type="creative_house"};
        var recipient=new Organization{Name="Recipient fixture",Type="supervisor"};
        var reviewer=new AppUser{ExternalSubject="fixture-reviewer"};
        db.Organizations.AddRange(owner,house,recipient);db.Users.Add(reviewer);
        db.Memberships.Add(new Membership{UserId=reviewer.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        var project=new Project{OrganizationId=owner.Id,CreatedBySubject="fixture-startup",Status=ProjectStatuses.Published,
            PublishedAtUtc=DateTimeOffset.UtcNow,PublishedBySubject=reviewer.ExternalSubject};
        db.Projects.Add(project);
        var json=JsonSerializer.Serialize(new {planSchemaVersion=1,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new(){["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new(){["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["Stage"],["تاریخ شروع"]=["1"],
                ["تاریخ پایان"]=["30"],["خروجی قابل تحویل فاز"]=["Output"],["شاخص فاز"]=["KPI"],
                ["هدف و واحد شاخص فاز"]=["1 unit"],["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=["100"],
                ["پرداخت فاز (تومان)"]=["100"],["زمان و شرایط پرداخت فاز"]=["Terms"]},
            ["3"]=new(){["بودجه کل پروژه (تومان)"]=["100"],["شرایط پیش‌پرداخت پروژه"]=["ندارد"]}
        }});
        var version=new ProjectVersion{ProjectId=project.Id,VersionNumber=1,Title="Fixture",CreatedBySubject="fixture-startup",
            ProposalDataJson=json,FundingTargetMinor=1000,FundingTargetCurrency="IRR",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);await db.SaveChangesAsync();await db.Entry(version).ReloadAsync();
        var association=new ProjectReceivingOrganization{ProjectId=project.Id,RegisteredOrganizationId=recipient.Id,
            ReviewedVersionNumber=1,SelectedBySubject=reviewer.ExternalSubject,CorrelationId="fixture-association"};
        db.ProjectReceivingOrganizations.Add(association);await db.SaveChangesAsync();
        var digest=ProjectPlanFingerprint.Compute(version);
        var proof=new VerifiedStoppageProof(reviewer.ExternalSubject,version.Id,digest,association.AssociationId,
            recipient.Id,"fixture-only-proof",Guid.NewGuid(),new string('a',64));
        var command=new StopProjectCommand(project.Id,version.Id,digest,association.AssociationId,"Unable to complete",Guid.NewGuid());
        async Task<StopProjectResult> Run(StopProjectCommand c,VerifiedStoppageProof? p,string role=SystemRoles.ProductOwner)
        {
            await using var writer=Db();
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),new Claim("roles",role)],"fixture"));
            return await new ProjectStoppageCommands(writer,new FixtureAdmission(p)).ExecuteAsync(caller,c);
        }
        Assert.Equal("aineh_authority_required",(await Run(command,proof)).Code);
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,reviewer);
        Assert.Equal("aineh_authority_required",(await Run(command,proof,SystemRoles.SystemAdmin)).Code);
        Assert.Equal("stoppage_evidence_not_verified",(await Run(command,null)).Code);
        Assert.Equal("approved_plan_changed",(await Run(command with {ExpectedVersionId=Guid.NewGuid()},proof)).Code);
        Assert.Equal("current_association_not_verified",(await Run(command,proof with {OrganizationId=Guid.NewGuid()})).Code);
        Assert.Empty(await db.AuditEvents.ToListAsync());
        var results=await Task.WhenAll(Run(command,proof),Run(command with {CommandId=Guid.NewGuid()},proof));
        Assert.Single(results,x=>x.Code=="applied");
        Assert.Single(results,x=>x.Code=="project_already_closed");
        Assert.Equal("project_already_closed",(await Run(command,proof)).Code);
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.project.stopped"));
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.Action=="execution.stoppage.publication_requested"));
        Assert.Empty(await db.FundingPayments.ToListAsync());
        Assert.Empty(await db.Set<ExecutionDisbursement>().ToListAsync());
        Assert.Equal(ProjectStatuses.Published,(await db.Projects.AsNoTracking().SingleAsync()).Status);

        // Cross-lane integration: terminal stop blocks start and reporting.
        var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",reviewer.ExternalSubject),
            new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
        var facts=new ExecutionStartFacts(1000,1000,true,true,true,true,false,false,true,true,true);
        var startProof=new ProjectStartProof(reviewer.ExternalSubject,"fixture-funding",version.Id,digest,
            association.AssociationId,recipient.Id,facts,[new(1,1,30)]);
        await using(var writer=Db())
        {
            var start=await new ProjectStartAuthorizationCommands(writer,new FixtureStartAdmission(startProof))
                .ExecuteAsync(caller,new(project.Id,version.Id,digest,association.AssociationId,new DateOnly(2028,1,1),Guid.NewGuid()));
            Assert.Equal("start_or_stop_already_recorded",start.Code);
        }
        await using(var writer=Db())
        {
            var reportProof=new VerifiedReportProof(reviewer.ExternalSubject,"fixture-report",null,null,null);
            var report=await new RecordedReportCommands(writer,new FixtureReportAdmission(reportProof))
                .ExecuteAsync(caller,new(new ReportIdentity(project.Id,version.Id,digest,1),
                    "APPROVED",Guid.NewGuid(),new string('b',64),0,Guid.NewGuid()));
            Assert.Equal("report_lifecycle_closed",report.Code);
        }
        Assert.Equal(2,await db.AuditEvents.CountAsync());
    }
}
