using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class PrincipalAcceptanceEndpointsTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Session(string? mobile):IPrincipalSessionVerifier
    {
        public Task<string?> ReadCurrentMobileAsync(string subject,string sid,string role,CancellationToken ct)=>Task.FromResult(mobile);
    }
    [Fact]
    public async Task ExactPendingTargetNeedsLiveSessionAndPostAppointmentOtp()
    {
        await using var db=Db();
        var user=new AppUser{ExternalSubject="fixture-target"};var other=new AppUser{ExternalSubject="fixture-other"};
        var org=new Organization{Name="Fixture",Type="creative_house"};
        db.Users.AddRange(user,other);db.Organizations.Add(org);
        foreach(var u in new[]{user,other})db.Memberships.Add(new Membership{UserId=u.Id,OrganizationId=org.Id,RoleId=SystemRoles.ProductOwnerId});
        await db.SaveChangesAsync();
        var at=DateTimeOffset.UtcNow.AddSeconds(-10);
        var appointment=new PrincipalDesignationEvent{ScopeKey="aineh",OrganizationId=org.Id,Revision=1,Kind=PrincipalDesignationKinds.Appointed,
            TargetUserId=user.Id,TargetSubject=user.ExternalSubject,ActorSubject="fixture-moon",EvidenceRef="fixture-appointment",CorrelationId=Guid.NewGuid().ToString(),OccurredAtUtc=at};
        db.PrincipalDesignationEvents.Add(appointment);await db.SaveChangesAsync();
        const string mobile="09120000100";var challenge=Guid.NewGuid();var sid=Guid.NewGuid().ToString("D");
        ClaimsPrincipal Caller(AppUser u,DateTimeOffset? consumed)
        {
            var claims=new List<Claim>{new("sub",u.ExternalSubject),new("roles",SystemRoles.ProductOwner),new("azp","moon-web"),new("session_state",sid)};
            if(consumed is DateTimeOffset when)
            {
                var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.ExternalSubject+"\n"+mobile))).ToLowerInvariant();
                claims.Add(new("moon_sms_proof",$"v1:{when.ToUnixTimeMilliseconds()}:{challenge:D}:{digest}"));
            }
            return new(new ClaimsIdentity(claims,"fixture"));
        }
        var fresh=at.AddSeconds(1);var live=new Session(mobile);var cmd=new PrincipalAcceptanceInput(1,Guid.NewGuid());var http=new DefaultHttpContext();
        async Task<IResult> Accept(ClaimsPrincipal caller,IPrincipalSessionVerifier session)
        {await using var writer=Db();return await PrincipalAcceptanceEndpoints.AcceptAsync("aineh",null,cmd,caller,http,writer,session,default);}
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAcceptanceEndpoints.ReadAsync("aineh",null,Caller(other,fresh),http,db,default)).StatusCode);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(other,fresh),live));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(user,null),live));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(user,at.AddSeconds(-1)),live));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(user,fresh),new Session(null)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(user,fresh),new Session("09120000101")));
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Accept(Caller(user,fresh),live)).StatusCode);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(user,fresh),live));
        Assert.Equal(2,await db.PrincipalDesignationEvents.CountAsync());
        await using(var tx=await db.Database.BeginTransactionAsync())
            Assert.True((await new ScopedCapabilityService(db).AuthorizeAsync(Caller(user,fresh),"aineh",org.Id,"project.stop")).Allowed);
    }
}
