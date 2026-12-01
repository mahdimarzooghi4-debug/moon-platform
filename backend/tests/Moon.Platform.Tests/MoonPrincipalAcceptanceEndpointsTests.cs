using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class MoonPrincipalAcceptanceEndpointsTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Session(string? mobile):IPrincipalSessionVerifier
    {
        public Task<string?> ReadCurrentMobileAsync(string subject,string sid,string role,CancellationToken ct)=>
            Task.FromResult(role==SystemRoles.SystemAdmin&&sid=="opaque-session"?mobile:null);
    }
    [Fact]
    public async Task OnlyExplicitOwnerBoundPendingTargetCanReadAndAcceptWithEnabledConfiguration()
    {
        await using var db=Db();
        var target=new AppUser{ExternalSubject="fixture-moon-target"};
        var other=new AppUser{ExternalSubject="fixture-moon-other"};
        db.Users.AddRange(target,other);await db.SaveChangesAsync();
        const string mobile="09120000100";
        var key=RandomNumberGenerator.GetBytes(32);
        var binding=new MoonOwnerAppointmentBinding(key);
        var commandId=Guid.NewGuid();var at=DateTimeOffset.UtcNow.AddSeconds(-10);
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent{ScopeKey="moon",Revision=1,
            Kind=PrincipalDesignationKinds.Appointed,TargetUserId=target.Id,TargetSubject=target.ExternalSubject,
            ActorSubject="fixture-owner",EvidenceRef=binding.Create(Guid.NewGuid(),target.Id,target.ExternalSubject,commandId,mobile)!,
            CorrelationId=commandId.ToString("D"),OccurredAtUtc=at});
        await db.SaveChangesAsync();
        IConfiguration Config(bool enabled,string? secret)=>new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?>{{"MoonOwnerPrincipal:AcceptanceEnabled",enabled?"true":"false"},{"MoonOwnerPrincipal:BindingKeyBase64",secret}}).Build();
        var configured=Config(true,Convert.ToBase64String(key));
        var disabled=Config(false,Convert.ToBase64String(key));
        var missing=Config(true,null);
        var wrong=Config(true,Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        ClaimsPrincipal Caller(AppUser u,bool admin=true,bool fresh=true)
        {
            var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.ExternalSubject+"\n"+mobile))).ToLowerInvariant();
            var claims=new List<Claim>{new("sub",u.ExternalSubject),new("azp","moon-web"),new("sid","opaque-session"),
                new("moon_sms_proof",$"v1:{at.AddSeconds(fresh?1:-1).ToUnixTimeMilliseconds()}:{Guid.NewGuid():D}:{digest}")};
            if(admin)claims.Add(new("roles",SystemRoles.SystemAdmin));
            return new(new ClaimsIdentity(claims,"fixture"));
        }
        var http=new DefaultHttpContext();var input=new PrincipalAcceptanceInput(1,Guid.NewGuid());
        async Task<IResult> Read(ClaimsPrincipal caller,IConfiguration config,Guid? org=null)
        {await using var reader=Db();return await MoonPrincipalAcceptanceEndpoints.ReadAsync(org,caller,http,reader,config,default);}
        async Task<IResult> Accept(ClaimsPrincipal caller,IConfiguration config,string? current=mobile,Guid? org=null)
        {await using var writer=Db();return await MoonPrincipalAcceptanceEndpoints.AcceptAsync(org,input,caller,http,writer,config,new Session(current),default);}
        Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read(Caller(target),disabled)).StatusCode);
        Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Accept(Caller(target),missing)).StatusCode);
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read(Caller(other),configured)).StatusCode);
        Assert.Equal(400,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read(Caller(target),configured,Guid.NewGuid())).StatusCode);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(target,false),configured));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(other),configured));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(target),wrong));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(target),configured,null));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(target,fresh:false),configured));
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Read(Caller(target),configured)).StatusCode);
        Assert.Equal(1,await db.PrincipalDesignationEvents.CountAsync());
        var result=await Accept(Caller(target),configured);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var view=Assert.IsType<MyMoonPrincipalAppointment>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Null(view.OrganizationId);Assert.Equal(2,view.Revision);Assert.Equal(PrincipalDesignationHistory.Accepted,view.State);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Accept(Caller(target),configured));
        Assert.Equal(2,await db.PrincipalDesignationEvents.CountAsync());
        Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
    }
}
