using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehStagedWorkspaceTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync() { await using var db = Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db = Db(); await TestPostgresDatabase.DeleteAsync(db); }
    private static ClaimsPrincipal Caller(AppUser user, params string[] roles) =>
        new(new ClaimsIdentity(new[] { new Claim("sub", user.ExternalSubject) }
            .Concat(roles.Select(r => new Claim("roles", r))), "fixture", "name", "roles"));

    [Fact]
    public async Task StagedManagerWorkspaceRequiresAcceptedDesignationAndRejectsLegacyFallback()
    {
        await using var db = Db();
        var house = new Organization { Name = "Aineh", Type = "creative_house", Status = "active" };
        var user = new AppUser { ExternalSubject = "staged-workspace-manager" };
        var member = new Membership { OrganizationId = house.Id, UserId = user.Id, RoleId = SystemRoles.CreativeHouseManagerId };
        db.Organizations.Add(house);
        db.Users.Add(user);
        db.Memberships.Add(member);
        await db.SaveChangesAsync();
        var caller = Caller(user, AccountRoleContract.CreativeHouseManager);
        var http = new DefaultHttpContext();
        async Task<IResult> Queue(ClaimsPrincipal actor) => await AinehProjectReviewQueueEndpoints.ListAsync(1,null,null,actor,http,db,default);
        async Task<IResult> Dashboard(ClaimsPrincipal actor) => await AinehDashboardEndpoints.ReadAsync(actor,http,db,default);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Queue(caller));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Dashboard(caller));
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,user);
        Assert.Equal(0,Assert.IsType<AinehReviewPage>(Assert.IsAssignableFrom<IValueHttpResult>(await Queue(caller)).Value).Total);
        var dashboard = Assert.IsType<AinehDashboardSnapshot>(Assert.IsAssignableFrom<IValueHttpResult>(await Dashboard(caller)).Value);
        Assert.Equal("full",dashboard.AccessScope);
        Assert.Equal(0,dashboard.SubmittedProjectReviewQueue);
        var diagnostic = Assert.IsType<AinehProjectAccess>(Assert.IsAssignableFrom<IValueHttpResult>(
            await AinehProjectAccessEndpoints.ReadAsync(caller,http,db,default)).Value);
        Assert.True(diagnostic.CreativeHouseManagerRole);
        Assert.True(diagnostic.EffectiveCreativeHouseManager);
        Assert.True(diagnostic.CanReadProjectWorkspaces);
        Assert.False(diagnostic.ProductOwnerRole);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Queue(Caller(user,AccountRoleContract.CreativeHouseUser)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Queue(Caller(user,AccountRoleContract.CreativeHouseManager,SystemRoles.ProductOwner)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Dashboard(Caller(user,AccountRoleContract.CreativeHouseManager,SystemRoles.ProductOwner)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Queue(Caller(user,SystemRoles.ProductOwner)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Dashboard(Caller(user,SystemRoles.ProductOwner)));
        member.IsActive = false;
        await db.SaveChangesAsync();
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Queue(caller));
    }
}
