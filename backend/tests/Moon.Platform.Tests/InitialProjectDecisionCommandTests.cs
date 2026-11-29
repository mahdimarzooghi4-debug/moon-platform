using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class InitialProjectDecisionCommandTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db = Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }
    private sealed class FixtureAdmission(bool authorized, string? evidence) : IInitialProjectDecisionAdmission
    {
        public Task<bool> AuthorizeAsync(ClaimsPrincipal caller, InitialProjectDecisionCommand command, MoonDbContext db, CancellationToken ct)
            => Task.FromResult(authorized);
        public Task<string?> ConfirmNoHistoricalParticipationAsync(Guid projectId, MoonDbContext db, CancellationToken ct)
            => Task.FromResult(evidence);
    }

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("REJECT")]
    public async Task InitialDecisionIsAtomicAndBoundToExactSubmittedPlan(string decision)
    {
        await using var db = Db();
        var owner = new Organization { Name="Startup fixture", Type="startup" };
        var house = new Organization { Name="Aineh fixture", Type="creative_house" };
        var recipient = new Organization { Name="Recipient fixture", Type="supervisor" };
        var otherRecipient = new Organization { Name="Other fixture", Type="emdad" };
        var reviewer = new AppUser { ExternalSubject="fixture-reviewer" };
        db.Organizations.AddRange(owner,house,recipient,otherRecipient);
        var delegateUser=new AppUser {ExternalSubject="fixture-delegate"};
        db.Users.AddRange(reviewer,delegateUser);
        db.Memberships.Add(new Membership {UserId=delegateUser.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        db.Memberships.Add(new Membership {UserId=reviewer.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        var project = new Project { OrganizationId=owner.Id,CreatedBySubject="fixture-startup",
            Status=ProjectStatuses.Submitted,SubmittedAtUtc=DateTimeOffset.UtcNow };
        db.Projects.Add(project);
        var json = JsonSerializer.Serialize(new {planSchemaVersion=1,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new() {["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new() {["راهکار اجرایی"]=["Solution"],["عنوان فاز"]=["Stage"],["تاریخ شروع"]=["A"],
                ["تاریخ پایان"]=["B"],["خروجی قابل تحویل فاز"]=["Output"],["شاخص فاز"]=["KPI"],
                ["هدف و واحد شاخص فاز"]=["1 unit"],["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=["100"],
                ["پرداخت فاز (تومان)"]=["100"],["زمان و شرایط پرداخت فاز"]=["Terms"]},
            ["3"]=new() {["بودجه کل پروژه (تومان)"]=["100"],["شرایط پیش‌پرداخت پروژه"]=["ندارد"]}
        }});
        var version = new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Fixture",
            CreatedBySubject="fixture-startup",ProposalDataJson=json,FundingTargetMinor=1000,FundingTargetCurrency="IRR",
            IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow};
        db.ProjectVersions.Add(version);
        await db.SaveChangesAsync();
        await db.Entry(version).ReloadAsync();
        var digest = ProjectPlanFingerprint.Compute(version);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest("fixture-startup","project.submitted","project",
            project.Id.ToString(),"fixture-submit",OrganizationId:owner.Id.ToString(),ProjectId:project.Id.ToString(),
            AfterJson:JsonSerializer.Serialize(new {VersionId=version.Id,CurrentVersionNumber=1,PlanDigest=digest,
                IsLocked=true,Status=ProjectStatuses.Submitted})));
        var command = new InitialProjectDecisionCommand(project.Id,version.Id,digest,decision,
            decision=="APPROVE"?recipient.Id:null,decision=="REJECT"?"fixture reason":null,Guid.NewGuid());
        async Task<InitialProjectDecisionResult> Run(InitialProjectDecisionCommand input, bool authorized=true,
            string? evidence="fixture-only-bank-history", string role=SystemRoles.ProductOwner, AppUser? actor=null)
        {
            await using var writer=Db();
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",(actor??reviewer).ExternalSubject),new Claim("roles",role)],"fixture"));
            return await new InitialProjectDecisionCommands(writer,new FixtureAdmission(authorized,evidence)).ExecuteAsync(caller,input);
        }
        Assert.Equal("aineh_authority_required",(await Run(command)).Code);
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,reviewer);
        Assert.Equal("aineh_authority_required",(await Run(command,actor:delegateUser)).Code);
        var principalCaller=new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub",reviewer.ExternalSubject),new Claim("roles",SystemRoles.ProductOwner)],"fixture"));
        await using(var writer=Db())
        {
            var grant=await new ScopedCapabilityService(writer).SetAsync(principalCaller,new(
                "aineh",house.Id,delegateUser.Id,decision=="APPROVE"?"project.approve_assign":"project.reject",
                true,0,Guid.NewGuid()));
            Assert.Equal("applied",grant.Code);
        }
        var opposite=decision=="APPROVE"
            ? command with {Decision="REJECT",ReceivingOrganizationId=null,RejectionReason="fixture",CommandId=Guid.NewGuid()}
            : command with {Decision="APPROVE",ReceivingOrganizationId=recipient.Id,RejectionReason=null,CommandId=Guid.NewGuid()};
        Assert.Equal("aineh_authority_required",(await Run(opposite,actor:delegateUser)).Code);
        Assert.Equal("aineh_authority_required",(await Run(command,false)).Code);
        Assert.Equal("aineh_authority_required",(await Run(command,role:SystemRoles.SystemAdmin)).Code);
        Assert.Equal("project_version_changed",(await Run(command with {ExpectedVersionId=Guid.NewGuid()})).Code);
        Assert.Equal("project_plan_digest_changed",(await Run(command with {ExpectedPlanDigest=new string('0',64)})).Code);
        Assert.Equal("historical_participation_not_verified",(await Run(command,evidence:null)).Code);
        if(decision=="APPROVE")
            Assert.Equal("receiving_organization_invalid",(await Run(command with {ReceivingOrganizationId=owner.Id})).Code);
        Assert.Empty(await db.ProjectReceivingOrganizations.ToListAsync());
        Assert.Equal(ProjectStatuses.Submitted,(await db.Projects.AsNoTracking().SingleAsync()).Status);
        var second = command with {CommandId=Guid.NewGuid(),ReceivingOrganizationId=decision=="APPROVE"?otherRecipient.Id:null};
        var outcomes=await Task.WhenAll(Run(command,actor:delegateUser),Run(second,actor:delegateUser));
        Assert.Single(outcomes,x=>x.Succeeded);
        Assert.Single(outcomes,x=>x.Code=="project_not_submitted");
        var stored=await db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal(owner.Id,stored.OrganizationId);
        Assert.Null(stored.PublishedAtUtc);
        Assert.Equal(decision=="APPROVE"?ProjectStatuses.Approved:ProjectStatuses.Rejected,stored.Status);
        Assert.Equal(decision=="APPROVE"?1:0,await db.ProjectReceivingOrganizations.CountAsync());
        Assert.Equal(decision=="APPROVE"?1:0,await db.AuditEvents.CountAsync(x=>x.Action=="project.publication_requested"));
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action=="project.initial_approval"||x.Action=="project.initial_rejection"));
        Assert.Equal(delegateUser.ExternalSubject,(await db.AuditEvents.AsNoTracking().SingleAsync(x=>x.Action=="project.initial_approval"||x.Action=="project.initial_rejection")).ActorSubject);
    }
}
