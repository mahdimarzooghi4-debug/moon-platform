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
    public async Task CentralRoleDoesNotCreateSyntheticDelegationHistory()
    {
        await using var db=Db();
        var admin=new AppUser{ExternalSubject="fixture-moon-admin"};
        var target=new AppUser{ExternalSubject="fixture-moon-target"};
        db.Users.AddRange(admin,target);await db.SaveChangesAsync();
        var command=new SetDelegatedCapabilityCommand("moon",null,target.Id,"finance.own.read",true,0,Guid.NewGuid());
        var result=await new ScopedCapabilityService(db,new Roles(target.ExternalSubject)).SetAsync(Caller(admin),command);
        Assert.Equal("central_delegation_retired",result.Code);
        Assert.Empty(await db.DelegatedCapabilityEvents.ToListAsync());
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
    }
}
