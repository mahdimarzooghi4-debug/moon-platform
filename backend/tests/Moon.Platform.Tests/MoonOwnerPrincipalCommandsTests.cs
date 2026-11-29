using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class MoonOwnerPrincipalCommandsTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Owner(VerifiedMoonOwnerAppointment? proof):IMoonOwnerAppointmentAuthority
    {
        public Task<VerifiedMoonOwnerAppointment?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand command,CancellationToken ct)=>Task.FromResult(proof);
    }
    private sealed class Account(string? mobile):IMoonPrincipalTargetAccount
    {
        public Task<string?> ReadEligibleMobileAsync(string subject,CancellationToken ct)=>Task.FromResult(mobile);
    }
    private sealed class Session(string? mobile):IPrincipalSessionVerifier
    {
        public Task<string?> ReadCurrentMobileAsync(string subject,string sessionId,string role,CancellationToken ct)=>
            Task.FromResult(role==SystemRoles.SystemAdmin?mobile:null);
    }
    [Fact]
    public async Task AppointmentRequiresIndependentOwnerAndExactMobileBeforeExplicitAcceptance()
    {
        await using var db=Db();
        var target=new AppUser{ExternalSubject="fixture-moon-owner-target"};
        db.Users.Add(target);await db.SaveChangesAsync();
        const string mobile="09120000100",wrong="09120000101";
        var binding=new MoonOwnerAppointmentBinding(RandomNumberGenerator.GetBytes(32));
        var proof=new VerifiedMoonOwnerAppointment(Guid.NewGuid(),"fixture-owner",mobile);
        var caller=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",target.ExternalSubject),
            new Claim("roles",SystemRoles.SystemAdmin)},"fixture"));
        var cmd=Guid.NewGuid();
        MoonOwnerPrincipalCommands Service(VerifiedMoonOwnerAppointment? owner,string? account,string? session)=>
            new(db,binding,new Owner(owner),new Account(account),new Session(session));
        Assert.False((await Service(null,mobile,mobile).AppointAsync(caller,target.Id,0,cmd)).Succeeded);
        Assert.False((await Service(proof,wrong,mobile).AppointAsync(caller,target.Id,0,cmd)).Succeeded);
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
        var appointed=await Service(proof,mobile,mobile).AppointAsync(caller,target.Id,0,cmd);
        Assert.True(appointed.Succeeded);Assert.Equal(PrincipalDesignationHistory.Pending,appointed.RecordedState!.State);
        var evt=await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync();
        Assert.DoesNotContain(mobile,evt.EvidenceRef);
        Assert.True(binding.Matches(evt,mobile));Assert.False(binding.Matches(evt,wrong));
        Assert.False((await Service(proof,mobile,mobile).AppointAsync(caller,target.Id,1,Guid.NewGuid())).Succeeded);
        Assert.False((await Service(proof,mobile,mobile).AcceptAsync(caller,target.Id,1,Guid.NewGuid())).Succeeded);
        // Wait for a post-appointment millisecond, not a fabricated future OTP.
        await Task.Delay(20);
        ClaimsPrincipal Login(string current,DateTimeOffset at,bool admin=true)
        {
            var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ExternalSubject+"\n"+current))).ToLowerInvariant();
            var claims=new List<Claim>{new("sub",target.ExternalSubject),new("azp","moon-web"),new("sid","opaque-fixture-session"),
                new("moon_sms_proof",$"v1:{at.ToUnixTimeMilliseconds()}:{Guid.NewGuid():D}:{digest}")};
            if(admin)claims.Add(new("roles",SystemRoles.SystemAdmin));
            return new(new ClaimsIdentity(claims,"fixture"));
        }
        var now=DateTimeOffset.UtcNow;
        Assert.False((await Service(proof,mobile,wrong).AcceptAsync(Login(wrong,now),target.Id,1,Guid.NewGuid())).Succeeded);
        Assert.False((await Service(proof,mobile,mobile).AcceptAsync(Login(mobile,evt.OccurredAtUtc.AddSeconds(-1)),target.Id,1,Guid.NewGuid())).Succeeded);
        Assert.False((await Service(proof,mobile,mobile).AcceptAsync(Login(mobile,now,false),target.Id,1,Guid.NewGuid())).Succeeded);
        Assert.False((await Service(proof,mobile,null).AcceptAsync(Login(mobile,now),target.Id,1,Guid.NewGuid())).Succeeded);
        var accepted=await Service(proof,mobile,mobile).AcceptAsync(Login(mobile,now),target.Id,1,Guid.NewGuid());
        Assert.True(accepted.Succeeded);Assert.Equal(PrincipalDesignationHistory.Accepted,accepted.RecordedState!.State);
        Assert.Equal(2,await db.PrincipalDesignationEvents.CountAsync());
    }

    private sealed class Termination(bool succeeded):IPrincipalOnlineSessionTerminator
    {
        public Task<bool> TerminatePriorOnlineSessionsAsync(string subject,DateTimeOffset revokedAt,CancellationToken ct)=>Task.FromResult(succeeded);
    }
    [Fact]
    public async Task OwnerReplacementAndRemovalCommitBeforeIndependentCleanup()
    {
        await using var db=Db();
        var first=new AppUser{ExternalSubject="fixture-first-owner-target"};
        var second=new AppUser{ExternalSubject="fixture-next-owner-target"};
        db.Users.AddRange(first,second);await db.SaveChangesAsync();
        const string mobile="09120000100";
        var binding=new MoonOwnerAppointmentBinding(RandomNumberGenerator.GetBytes(32));
        var caller=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("roles",SystemRoles.SystemAdmin)},"fixture"));
        var firstProof=new VerifiedMoonOwnerAppointment(Guid.NewGuid(),"fixture-owner",mobile);
        var nextProof=new VerifiedMoonOwnerAppointment(Guid.NewGuid(),"fixture-owner",mobile);
        var revokeProof=new VerifiedMoonOwnerAppointment(Guid.NewGuid(),"fixture-owner","");
        MoonOwnerPrincipalCommands Service(VerifiedMoonOwnerAppointment? proof)=>
            new(db,binding,new Owner(proof),new Account(mobile),new Session(mobile));
        Assert.True((await Service(firstProof).AppointAsync(caller,first.Id,0,Guid.NewGuid())).Succeeded);
        Assert.False((await Service(null).ChangeAsync(caller,PrincipalDesignationOperations.Replace,second.Id,1,Guid.NewGuid(),new Termination(true))).Result.Succeeded);
        Assert.False((await Service(firstProof).ChangeAsync(caller,PrincipalDesignationOperations.Replace,second.Id,1,Guid.NewGuid(),new Termination(true))).Result.Succeeded);
        var changed=await Service(nextProof).ChangeAsync(caller,PrincipalDesignationOperations.Replace,second.Id,1,Guid.NewGuid(),new Termination(false));
        Assert.True(changed.Result.Succeeded);
        Assert.Equal(PrincipalDesignationHistory.Pending,changed.Result.RecordedState!.State);
        Assert.Equal(second.Id,changed.Result.RecordedState.RecordedUserId);
        Assert.Equal("online_sessions_unverified",changed.OnlineSessionCleanup);
        Assert.Equal("verified_online_sessions",await new PrincipalOnlineSessionTermination(db,new Termination(true)).ReconcileAsync(changed.RevocationId!.Value));
        Assert.Equal("already_verified",await new PrincipalOnlineSessionTermination(db,new Termination(true)).ReconcileAsync(changed.RevocationId.Value));
        var removed=await Service(revokeProof).ChangeAsync(caller,PrincipalDesignationOperations.Revoke,second.Id,3,Guid.NewGuid(),new Termination(true));
        Assert.True(removed.Result.Succeeded);
        Assert.Equal(PrincipalDesignationHistory.Vacant,removed.Result.RecordedState!.State);
        Assert.Equal("verified_online_sessions",removed.OnlineSessionCleanup);
        Assert.False((await Service(revokeProof).ChangeAsync(caller,PrincipalDesignationOperations.Revoke,second.Id,4,Guid.NewGuid(),new Termination(true))).Result.Succeeded);
        Assert.Equal(4,await db.PrincipalDesignationEvents.CountAsync());
    }
}
