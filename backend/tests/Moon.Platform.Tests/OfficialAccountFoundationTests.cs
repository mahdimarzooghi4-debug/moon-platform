using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class OfficialAccountFoundationTests : IAsyncLifetime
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
    private sealed class FixtureAdmission(OfficialAccountCommandProof? proof) : IOfficialAccountAdmission
    {
        public Task<OfficialAccountCommandProof?> VerifyAsync(ClaimsPrincipal caller, OfficialAccountCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult(proof);
    }
    [Fact]
    public async Task SettingsRequireOrganizationPrincipalAndIndependentDocumentVerification()
    {
        await using var db = Db();
        var org = new Organization { Name = "Fixture Emdad", Type = "emdad" };
        var user = new AppUser { ExternalSubject = "fixture-org-manager" };
        var admin = new AppUser { ExternalSubject = "fixture-moon-reviewer" };
        db.Organizations.Add(org);
        db.Users.AddRange(user,admin);
        db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = org.Id, RoleId = SystemRoles.OrganizationManagerId });
        await db.SaveChangesAsync();
        var orgCaller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub",user.ExternalSubject),new Claim("roles",AccountRoleContract.OrganizationManager)],"fixture"));
        var moonCaller = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub",admin.ExternalSubject),new Claim("roles",SystemRoles.SystemAdmin)],"fixture"));
        var http = new DefaultHttpContext();
        await using var writer = Db();
        var name = new UpdateOrganizationName("نام جدید",org.Name);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await OrganizationPanelEndpoints.UpdateProfileAsync(org.Id,name,orgCaller,http,writer,default));
        await PrincipalAcceptanceFixture.AcceptAsync(db,PrincipalDesignationHistory.OrganizationScope(org.Id),org.Id,user);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await OrganizationPanelEndpoints.UpdateProfileAsync(org.Id,name,orgCaller,http,writer,default)).StatusCode);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await OrganizationPanelEndpoints.UpdateProfileAsync(org.Id,name with { Name = "نام دیگر" },orgCaller,http,writer,default)).StatusCode);

        const string sheba = "IR710570029971601460641001";
        var entry = new OfficialAccountDocument(sheba,"fixture-bank-1",true,0,Guid.NewGuid());
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await OfficialAccountPanelEndpoints.RegisterDocumentAsync(org.Id,entry,moonCaller,http,writer,default));
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await OfficialAccountPanelEndpoints.RegisterDocumentAsync(org.Id,entry,orgCaller,http,writer,default)).StatusCode);
        var pending = Assert.IsType<OfficialAccountPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(
            await OfficialAccountPanelEndpoints.ReadAsync(org.Id,orgCaller,http,writer,default)).Value);
        Assert.Equal("registration_recorded",pending.Status);
        Assert.Equal("1001",pending.LastFour);
        var review = entry with { ExpectedRevision = 1, CommandId = Guid.NewGuid(), DocumentationReference = "fixture-bank-2" };
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await OfficialAccountPanelEndpoints.VerifyDocumentAsync(org.Id,review,orgCaller,http,writer,default));
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await OfficialAccountPanelEndpoints.VerifyDocumentAsync(org.Id,review with { Sheba = "IR220000000000000000000001" },
                moonCaller,http,writer,default)).StatusCode);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await OfficialAccountPanelEndpoints.VerifyDocumentAsync(org.Id,review,moonCaller,http,writer,default)).StatusCode);
        var rows = await db.OfficialAccountEvents.AsNoTracking().OrderBy(x => x.Revision).ToListAsync();
        Assert.True(OfficialAccountHistory.Replay(org.Id,rows).HasRecordedVerification);
        Assert.DoesNotContain(sheba,JsonSerializer.Serialize(rows));
    }

    [Fact]
    public async Task RegistrationVerificationReplacementAndConcurrentWritesPreserveHistory()
    {
        await using var db = Db();
        var org = new Organization { Name="Fixture org", Type="supervisor" };
        var other = new Organization { Name="Other fixture", Type="emdad" };
        var company = new Organization { Name="Company fixture", Type="company" };
        var user = new AppUser { ExternalSubject="fixture-org" };
        var admin = new AppUser { ExternalSubject="fixture-moon" };
        db.Organizations.AddRange(org,other,company);
        db.Users.AddRange(user,admin);
        db.Memberships.Add(new Membership { UserId=user.Id,OrganizationId=org.Id,RoleId=SystemRoles.SupervisorId });
        await db.SaveChangesAsync();
        Assert.Empty(await db.OfficialAccountEvents.ToListAsync());
        async Task<OfficialAccountCommandResult> Run(OfficialAccountCommand cmd, AppUser actor, string role, bool verified=true)
        {
            await using var writer=Db();
            var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",actor.ExternalSubject),new Claim("roles",role)],"fixture"));
            return await new OfficialAccountCommands(writer,new FixtureAdmission(verified
                ? new OfficialAccountCommandProof(actor.ExternalSubject,"fixture-only-evidence"):null)).ExecuteAsync(caller,cmd);
        }
        var a=Guid.NewGuid(); var b=Guid.NewGuid();
        OfficialAccountCommand Cmd(string kind,Guid account,int rev) => new(org.Id,account,kind,rev,Guid.NewGuid());
        var register=Cmd("REGISTERED",a,0);
        Assert.Equal("account_authority_required",(await Run(register,user,SystemRoles.Supervisor)).Code);
        await PrincipalAcceptanceFixture.AcceptAsync(db,PrincipalDesignationHistory.OrganizationScope(org.Id),org.Id,user);
        // A central admin is authorized without designation, but cannot verify
        // a nonexistent registration or bypass the version/evidence checks.
        Assert.Equal("account_revision_changed",(await Run(Cmd("VERIFIED",a,1),admin,SystemRoles.SystemAdmin)).Code);
        Assert.Equal("account_authority_required",(await Run(Cmd("VERIFIED",a,1),admin,SystemRoles.Company)).Code);
        Assert.Empty(await db.OfficialAccountEvents.ToListAsync());
        Assert.False(await db.PrincipalDesignationEvents.AnyAsync(x=>x.ScopeKey=="moon"));
        Assert.Equal("account_evidence_not_verified",(await Run(register,user,SystemRoles.Supervisor,false)).Code);
        Assert.Equal("account_authority_required",(await Run(register with {OrganizationId=other.Id},user,SystemRoles.Supervisor)).Code);
        Assert.Equal("registered_organization_required",(await Run(register with {OrganizationId=company.Id},user,SystemRoles.Supervisor)).Code);
        var orgCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",user.ExternalSubject),
            new Claim("roles",SystemRoles.Supervisor)],"fixture"));
        var moonCaller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",admin.ExternalSubject),
            new Claim("roles",SystemRoles.SystemAdmin)],"fixture"));
        using var noSource=new ServiceCollection().BuildServiceProvider();
        using var orgSource=new ServiceCollection().AddSingleton<IOfficialAccountAdmission>(
            new FixtureAdmission(new(user.ExternalSubject,"fixture-only-registration"))).BuildServiceProvider();
        using var moonSource=new ServiceCollection().AddSingleton<IOfficialAccountAdmission>(
            new FixtureAdmission(new(admin.ExternalSubject,"fixture-only-verification"))).BuildServiceProvider();
        using var ambiguousSource=new ServiceCollection().AddSingleton<IOfficialAccountAdmission>(new FixtureAdmission(null))
            .AddSingleton<IOfficialAccountAdmission>(new FixtureAdmission(null)).BuildServiceProvider();
        DefaultHttpContext Context(IServiceProvider services)=>new(){RequestServices=services};
        var request=new RegisterOfficialAccount(a,0,register.CommandId);
        await using(var writer=Db())
        {
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OfficialAccountPanelEndpoints.RegisterAsync(
                other.Id,request,orgCaller,Context(orgSource),writer,default));
            Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await OfficialAccountPanelEndpoints.RegisterAsync(
                org.Id,request,orgCaller,Context(noSource),writer,default)).StatusCode);
            Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await OfficialAccountPanelEndpoints.RegisterAsync(
                org.Id,request,orgCaller,Context(ambiguousSource),writer,default)).StatusCode);
            Assert.Empty(await writer.OfficialAccountEvents.ToListAsync());
            var registered=await OfficialAccountPanelEndpoints.RegisterAsync(org.Id,request,orgCaller,Context(orgSource),writer,default);
            Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(registered).StatusCode);
            var registeredView=Assert.IsType<OfficialAccountPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(registered).Value);
            Assert.Equal("registration_recorded",registeredView.Status);
            Assert.Equal(a,registeredView.AccountRef);
            Assert.True(registeredView.EvidenceSourceAvailable);
            Assert.DoesNotContain("fixture-only-registration",JsonSerializer.Serialize(registeredView));
        }
        Assert.Equal("account_command_already_recorded",(await Run(register,user,SystemRoles.Supervisor)).Code);
        var verify=Cmd("VERIFIED",a,1);
        Assert.Equal("account_authority_required",(await Run(verify,user,SystemRoles.Supervisor)).Code);
        Assert.Equal("account_registration_mismatch",(await Run(verify with {AccountRef=b},admin,SystemRoles.SystemAdmin)).Code);
        await using(var writer=Db())
        {
            var verification=new VerifyOfficialAccount(a,1,verify.CommandId);
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OfficialAccountPanelEndpoints.VerifyAsync(
                org.Id,verification,orgCaller,Context(moonSource),writer,default));
            Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await OfficialAccountPanelEndpoints.VerifyAsync(
                org.Id,verification,moonCaller,Context(noSource),writer,default)).StatusCode);
            var invalid=await OfficialAccountPanelEndpoints.VerifyAsync(org.Id,verification with {AccountRef=b},
                moonCaller,Context(moonSource),writer,default);
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(invalid).StatusCode);
            var read=await OfficialAccountPanelEndpoints.ReadMoonAsync(org.Id,moonCaller,Context(moonSource),writer,default);
            Assert.Equal("registration_recorded",Assert.IsType<OfficialAccountPanelView>(
                Assert.IsAssignableFrom<IValueHttpResult>(read).Value).Status);
            var accepted=await OfficialAccountPanelEndpoints.VerifyAsync(org.Id,verification,moonCaller,Context(moonSource),writer,default);
            Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(accepted).StatusCode);
            var view=Assert.IsType<OfficialAccountPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(accepted).Value);
            Assert.Equal("verification_recorded",view.Status);Assert.Equal(a,view.AccountRef);
            Assert.Equal(2,view.Revision);
        }
        var caller=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub",user.ExternalSubject),new Claim("roles",SystemRoles.Supervisor)],"fixture"));
        await using(var reader=Db())
        {
            var http=new DefaultHttpContext();
            var result=await OfficialAccountPanelEndpoints.ReadAsync(org.Id,caller,http,reader,default);
            var view=Assert.IsType<OfficialAccountPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
            Assert.Equal("verification_recorded",view.Status);Assert.Equal(2,view.Revision);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
        }
        await using(var reader=Db())
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await OfficialAccountPanelEndpoints.ReadAsync(other.Id,caller,new DefaultHttpContext(),reader,default));
        var candidates=await Task.WhenAll(Run(Cmd("REGISTERED",b,2),user,SystemRoles.Supervisor),
            Run(Cmd("REGISTERED",Guid.NewGuid(),2),user,SystemRoles.Supervisor));
        Assert.Single(candidates,x=>x.Code=="applied");
        Assert.Single(candidates,x=>x.Code=="account_revision_changed");
        var rows=await db.OfficialAccountEvents.AsNoTracking().OrderBy(x=>x.Revision).ToListAsync();
        var current=OfficialAccountHistory.Replay(org.Id,rows);
        Assert.False(current.HasRecordedVerification);
        Assert.Equal(3,current.Revision);
        await using(var reader=Db())
        {
            var stale=await OfficialAccountPanelEndpoints.VerifyAsync(org.Id,new(a,2,Guid.NewGuid()),
                moonCaller,Context(moonSource),reader,default);
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
            var view=Assert.IsType<OfficialAccountPanelView>(Assert.IsAssignableFrom<IValueHttpResult>(
                await OfficialAccountPanelEndpoints.ReadMoonAsync(org.Id,moonCaller,Context(noSource),reader,default)).Value);
            Assert.Equal("registration_recorded",view.Status);
            Assert.False(view.EvidenceSourceAvailable);
            Assert.Equal(current.AccountRef,view.AccountRef);
        }
        Assert.Equal("account_registration_mismatch",(await Run(Cmd("VERIFIED",a,3),admin,SystemRoles.SystemAdmin)).Code);
        Assert.Equal("applied",(await Run(Cmd("VERIFIED",current.AccountRef!.Value,3),admin,SystemRoles.SystemAdmin)).Code);
        Assert.Equal(4,await db.OfficialAccountEvents.CountAsync());
        Assert.Equal(4,await db.AuditEvents.CountAsync(x=>x.SubjectType=="organization_official_account"));
        Assert.Equal(a,rows[0].AccountRef);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.official_account_events SET \"AccountRef\" = {b} WHERE \"Id\" = {rows[0].Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM moon.official_account_events WHERE \"Id\" = {rows[0].Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlRawAsync("TRUNCATE moon.official_account_events"));
        Assert.Throws<InvalidOperationException>(()=>OfficialAccountHistory.Replay(org.Id,[rows[0],rows[2]]));
    }
}
