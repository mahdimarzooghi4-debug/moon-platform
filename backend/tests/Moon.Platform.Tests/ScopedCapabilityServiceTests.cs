using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Common.Auditing;
using Npgsql;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ScopedCapabilityServiceTests : IAsyncLifetime
{
    // Never drop the database named by the input connection string.
    private readonly string connection = new NpgsqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only")
        {Database="moon_test_"+Guid.NewGuid().ToString("N")}.ConnectionString;
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await db.Database.EnsureDeletedAsync();}
    private static ClaimsPrincipal Caller(AppUser u)=>new(new ClaimsIdentity(
        [new Claim("sub",u.ExternalSubject),new Claim("roles",SystemRoles.ProductOwner)],"fixture"));

    [Fact]
    public async Task DelegationIsScopedVersionedNondelegableAndSurvivesVacancy()
    {
        await using var db=Db();
        var house=new Organization{Name="Fixture",Type="creative_house"};
        var principal=new AppUser{ExternalSubject="fixture-principal"};
        var successor=new AppUser{ExternalSubject="fixture-successor"};
        var subordinate=new AppUser{ExternalSubject="fixture-subordinate"};
        db.Organizations.Add(house);db.Users.AddRange(principal,successor,subordinate);
        foreach(var u in new[]{principal,successor,subordinate})
            db.Memberships.Add(new Membership{UserId=u.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId});
        await db.SaveChangesAsync();
        PrincipalDesignationEvent Event(AppUser u,string kind,int revision,Guid? previous,string actor)=>new()
        {
            ScopeKey="aineh",OrganizationId=house.Id,TargetUserId=u.Id,TargetSubject=u.ExternalSubject,
            Kind=kind,Revision=revision,PreviousEventId=previous,ActorSubject=actor,EvidenceRef="fixture-only",
            CorrelationId=Guid.NewGuid().ToString(),OccurredAtUtc=DateTimeOffset.UtcNow
        };
        async Task Insert(PrincipalDesignationEvent e){db.PrincipalDesignationEvents.Add(e);await db.SaveChangesAsync();}
        var appointed=Event(principal,"APPOINTED",1,null,"fixture-moon");await Insert(appointed);
        var accepted=Event(principal,"ACCEPTED",2,appointed.Id,principal.ExternalSubject);await Insert(accepted);
        var command=new SetDelegatedCapabilityCommand("aineh",house.Id,subordinate.Id,"project.stop",true,0,Guid.NewGuid());
        async Task<ScopedCapabilityResult> Set(AppUser u,SetDelegatedCapabilityCommand cmd)
        {await using var w=Db();return await new ScopedCapabilityService(w).SetAsync(Caller(u),cmd);}
        async Task<string> Check(AppUser u,string op)
        {
            await using var w=Db();await using var tx=await w.Database.BeginTransactionAsync();
            return (await new ScopedCapabilityService(w).AuthorizeAsync(Caller(u),"aineh",house.Id,op)).Code;
        }
        Assert.Equal("delegation_required",await Check(subordinate,"project.stop"));
        Assert.Equal("principal_required",(await Set(subordinate,command)).Code);
        Assert.Equal("invalid_delegation_command",(await Set(principal,command with {Operation=PrincipalCapabilityBoundary.ManageSubordinateAccess})).Code);
        Assert.Equal("applied",(await Set(principal,command)).Code);
        Assert.Equal("allowed",await Check(subordinate,"project.stop"));
        Assert.Equal("delegation_required",await Check(subordinate,"project.start.authorize"));
        Assert.Equal("principal_required",await Check(subordinate,PrincipalCapabilityBoundary.ManageSubordinateAccess));
        var revoked=Event(principal,"REVOKED",3,accepted.Id,"fixture-moon");await Insert(revoked);
        Assert.Equal("allowed",await Check(subordinate,"project.stop"));
        Assert.Equal("delegation_required",await Check(principal,"project.stop"));
        Assert.Equal("principal_required",(await Set(principal,command)).Code);
        var next=Event(successor,"APPOINTED",4,revoked.Id,"fixture-moon");await Insert(next);
        await Insert(Event(successor,"ACCEPTED",5,next.Id,successor.ExternalSubject));
        var revoke=command with {Grant=false,ExpectedRevision=1,CommandId=Guid.NewGuid()};
        var outcomes=await Task.WhenAll(Set(successor,revoke),Set(successor,revoke with {CommandId=Guid.NewGuid()}));
        Assert.Single(outcomes,x=>x.Code=="applied");
        Assert.Single(outcomes,x=>x.Code=="delegation_revision_changed");
        Assert.Equal("delegation_required",await Check(subordinate,"project.stop"));
        Assert.Equal(2,await db.DelegatedCapabilityEvents.CountAsync());
        Assert.Equal(2,await db.AuditEvents.CountAsync(a=>a.Action=="identity.delegation.recorded"));
        await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlRawAsync("DELETE FROM moon.delegated_capability_events"));
        Assert.Equal("applied",(await Set(successor,command with {ExpectedRevision=2,CommandId=Guid.NewGuid()})).Code);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest("fixture-actor","identity.user.deactivated","user",
            subordinate.Id.ToString(),Guid.NewGuid().ToString()));
        Assert.Equal("authority_interrupted",await Check(subordinate,"project.stop"));
    }
}
