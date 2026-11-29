using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MoonDelegationEndpointsTests : IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Roles(string? allowed):IMoonInternalRoleVerifier
    {
        public Task<bool> IsActiveMoonAdminAsync(string subject,CancellationToken ct)=>Task.FromResult(subject==allowed);
    }
    private static ClaimsPrincipal Caller(AppUser u)=>new(new ClaimsIdentity([new Claim("sub",u.ExternalSubject),new Claim("roles",SystemRoles.SystemAdmin)],"fixture"));
    [Fact]
    public async Task GrantNeedsAcceptedPrincipalAndVerifiedTargetButRevocationDoesNotNeedLiveRole()
    {
        await using var db=Db();
        var principal=new AppUser{ExternalSubject="fixture-moon-principal"};
        var target=new AppUser{ExternalSubject="fixture-moon-target"};
        var other=new AppUser{ExternalSubject="fixture-other"};
        db.Users.AddRange(principal,target,other);await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"moon",null,principal);
        var cmd=new PanelDelegationChange(target.Id,"finance.own.read",true,0,Guid.NewGuid());
        var no=new Roles(null);var yes=new Roles(target.ExternalSubject);
        var http=new DefaultHttpContext();
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await MoonDelegationEndpoints.ReadAsync(target.Id,Caller(other),http,db,yes,default));
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await MoonDelegationEndpoints.ReadAsync(other.Id,Caller(principal),http,db,no,default)).StatusCode);
        Assert.Equal(400,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await MoonDelegationEndpoints.ChangeAsync(cmd,Caller(principal),http,db,no,default)).StatusCode);
        Assert.Equal("target_not_eligible",(await new ScopedCapabilityService(db).SetAsync(Caller(principal),new("moon",null,target.Id,cmd.Operation,true,0,Guid.NewGuid()))).Code);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await MoonDelegationEndpoints.ChangeAsync(cmd,Caller(principal),http,db,yes,default)).StatusCode);
        var row=Assert.IsType<MoonDelegationView>(Assert.IsAssignableFrom<IValueHttpResult>(await MoonDelegationEndpoints.ReadAsync(target.Id,Caller(principal),http,db,no,default)).Value);
        Assert.False(row.Eligible);Assert.True(row.Permissions.Single(x=>x.Operation==cmd.Operation).RecordedGrant);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await MoonDelegationEndpoints.ChangeAsync(cmd with{Grant=false,ExpectedRevision=1,CommandId=Guid.NewGuid()},Caller(principal),http,db,no,default)).StatusCode);
        Assert.Equal(2,await db.DelegatedCapabilityEvents.CountAsync());
    }
}
