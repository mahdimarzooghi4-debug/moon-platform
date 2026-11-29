using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalDesignationCommandTests : IAsyncLifetime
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
    private sealed class FixtureVerifier(VerifiedPrincipalCommandEvidence? proof) : IPrincipalCommandEvidenceVerifier
    {
        public Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,
            PrincipalDesignationCommand command, CancellationToken ct) => Task.FromResult(proof);
    }
    private static ClaimsPrincipal Caller(string subject, bool admin = false) =>
        new(new ClaimsIdentity(admin ? [new Claim("sub",subject), new Claim("roles",SystemRoles.SystemAdmin)]
            : [new Claim("sub",subject)],"fixture"));
    private static VerifiedPrincipalCommandEvidence Proof(string actor, bool owner = false, bool moon = false, bool mobile = false) =>
        new(actor,"fixture-only-verified-evidence",owner,moon,mobile);

    [Fact]
    public async Task ExplicitAuthorityAcceptanceReplacementAndAuditAreTransactional()
    {
        await using var db = Db();
        var moon = new AppUser { ExternalSubject = "fixture-moon" };
        var nextMoon = new AppUser { ExternalSubject = "fixture-next-moon" };
        var first = new AppUser { ExternalSubject = "fixture-aineh" };
        var next = new AppUser { ExternalSubject = "fixture-next-aineh" };
        var outsider = new AppUser { ExternalSubject = "fixture-outsider" };
        var house = new Organization {Name="Fixture",Type="creative_house"};
        db.Users.AddRange(moon,nextMoon,first,next,outsider);
        db.Organizations.Add(house);
        db.Memberships.AddRange(
            new Membership {UserId=first.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId},
            new Membership {UserId=next.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        await db.SaveChangesAsync();

        PrincipalDesignationCommand Cmd(string scope, Guid? org, string op, AppUser user, int revision) =>
            new(scope,org,op,user.Id,revision,Guid.NewGuid());
        async Task<PrincipalCommandResult> Run(PrincipalDesignationCommand command, string subject,
            VerifiedPrincipalCommandEvidence? proof, bool admin = false)
        {
            await using var writer = Db();
            return await new PrincipalDesignationCommands(writer,new FixtureVerifier(proof))
                .ExecuteAsync(Caller(subject,admin),command);
        }

        var appointMoon = Cmd("moon",null,"APPOINT",moon,0);
        Assert.Equal("authority_not_verified",(await Run(appointMoon,moon.ExternalSubject,null,true)).Code);
        Assert.Equal("authority_not_verified",(await Run(appointMoon,moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true)).Code);
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
        Assert.True((await Run(appointMoon,"fixture-owner",Proof("fixture-owner",owner:true))).Succeeded);
        Assert.Equal("command_already_recorded",(await Run(appointMoon,"fixture-owner",Proof("fixture-owner",owner:true))).Code);
        var appointHouse = Cmd("aineh",house.Id,"APPOINT",first,0);
        Assert.Equal("moon_principal_required",(await Run(appointHouse,moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true)).Code);
        var acceptMoon = Cmd("moon",null,"ACCEPT",moon,1);
        Assert.Equal("mobile_acceptance_not_verified",(await Run(acceptMoon,moon.ExternalSubject,Proof(moon.ExternalSubject))).Code);
        Assert.Equal("pending_target_required",(await Run(acceptMoon,outsider.ExternalSubject,Proof(outsider.ExternalSubject,mobile:true))).Code);
        Assert.True((await Run(acceptMoon,moon.ExternalSubject,Proof(moon.ExternalSubject,mobile:true))).Succeeded);
        Assert.Equal("target_not_eligible",(await Run(Cmd("aineh",house.Id,"APPOINT",outsider,0),moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true)).Code);
        Assert.True((await Run(appointHouse,moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true)).Succeeded);
        Assert.True((await Run(Cmd("aineh",house.Id,"ACCEPT",first,1),first.ExternalSubject,Proof(first.ExternalSubject,mobile:true))).Succeeded);
        var replace = Cmd("aineh",house.Id,"REPLACE",next,2);
        Assert.Equal("authority_not_verified",(await Run(replace,first.ExternalSubject,Proof(first.ExternalSubject,mobile:true))).Code);
        var result = await Run(replace,moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true);
        Assert.True(result.Succeeded);
        Assert.Equal(4,result.RecordedState!.Revision);
        Assert.Equal(PrincipalDesignationHistory.Pending,result.RecordedState.State);
        Assert.Equal(next.Id,result.RecordedState.RecordedUserId);
        Assert.Equal("pending_target_required",(await Run(Cmd("aineh",house.Id,"ACCEPT",first,4),first.ExternalSubject,Proof(first.ExternalSubject,mobile:true))).Code);
        Assert.Equal("principal_revision_changed",(await Run(Cmd("aineh",house.Id,"ACCEPT",next,3),next.ExternalSubject,Proof(next.ExternalSubject,mobile:true))).Code);
        Assert.True((await Run(Cmd("moon",null,"REPLACE",nextMoon,2),"fixture-owner",Proof("fixture-owner",owner:true))).Succeeded);
        Assert.Equal("moon_principal_required",(await Run(Cmd("aineh",house.Id,"REVOKE",next,4),moon.ExternalSubject,Proof(moon.ExternalSubject,moon:true),true)).Code);
        Assert.Equal(8,await db.PrincipalDesignationEvents.CountAsync());
        Assert.Equal(6,await db.AuditEvents.CountAsync(x=>x.Action=="identity.principal.designation"));
        Assert.Equal(2,await db.Memberships.CountAsync());
    }
}
