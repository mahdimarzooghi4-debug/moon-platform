using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalSessionFenceTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}

    [Fact]
    public async Task CommittedRevocationInvalidatesOldBearerAndRefreshWithoutElevatingNewSession()
    {
        await using var db=Db();
        var user=new AppUser{ExternalSubject="fixture-outgoing"};var other=new AppUser{ExternalSubject="fixture-other"};
        db.Users.AddRange(user,other);await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"moon",null,user);
        var accepted=await db.PrincipalDesignationEvents.SingleAsync(x=>x.Kind==PrincipalDesignationKinds.Accepted);
        var revoked=DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddSeconds(1).ToUnixTimeMilliseconds());
        var now=revoked.AddSeconds(3);
        ClaimsPrincipal Caller(AppUser u,DateTimeOffset? consumed,bool duplicate=false,string client="moon-web")
        {
            var claims=new List<Claim>{new("sub",u.ExternalSubject),new("roles",SystemRoles.SystemAdmin),new("azp",client),new("iat",now.ToUnixTimeSeconds().ToString())};
            if(consumed is DateTimeOffset at)
            {
                var proof=$"v1:{at.ToUnixTimeMilliseconds()}:{Guid.NewGuid():D}:{new string('a',64)}";
                claims.Add(new("moon_sms_proof",proof));
                if(duplicate)claims.Add(new("moon_sms_proof",proof));
            }
            return new(new ClaimsIdentity(claims,"fixture"));
        }
        Assert.True(await PrincipalSessionFence.AllowsAsync(db,Caller(user,null),now,default));
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey="moon",Revision=3,PreviousEventId=accepted.Id,Kind=PrincipalDesignationKinds.Revoked,
            TargetUserId=user.Id,TargetSubject=user.ExternalSubject,ActorSubject="fixture-owner",
            EvidenceRef="fixture-revocation",CorrelationId=Guid.NewGuid().ToString(),OccurredAtUtc=revoked
        });
        await db.SaveChangesAsync();
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,null),now,default));
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,revoked.AddSeconds(-1)),now,default));
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,revoked),now,default));
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,now.AddSeconds(1)),now,default));
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,revoked.AddSeconds(1),duplicate:true),now,default));
        Assert.False(await PrincipalSessionFence.AllowsAsync(db,Caller(user,revoked.AddSeconds(1),client:"other"),now,default));
        Assert.True(await PrincipalSessionFence.AllowsAsync(db,Caller(other,null),now,default));
        var fresh=Caller(user,revoked.AddSeconds(1));
        Assert.True(await PrincipalSessionFence.AllowsAsync(db,fresh,now,default));
        await using var tx=await db.Database.BeginTransactionAsync();
        Assert.False((await new ScopedCapabilityService(db).AuthorizeAsync(fresh,"moon",null,PrincipalCapabilityBoundary.ManageSubordinateAccess)).Allowed);
    }
}
