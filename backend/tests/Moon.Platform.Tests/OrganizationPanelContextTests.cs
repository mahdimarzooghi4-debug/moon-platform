using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class OrganizationPanelContextTests : IAsyncLifetime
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
    [Fact]
    public async Task ContextsRequireSignedRoleAndLiveMembershipAndNeverIncludeOtherOrganizations()
    {
        await using var db = Db();
        var user = new AppUser { ExternalSubject="fixture-user" };
        var a = new Organization { Name="A", Type="supervisor" };
        var b = new Organization { Name="B", Type="supervisor" };
        var c = new Organization { Name="C", Type="supervisor", Status="inactive" };
        var d = new Organization { Name="D", Type="startup" };
        var e = new Organization { Name="E", Type="supervisor" };
        db.Users.Add(user);
        db.Organizations.AddRange(a,b,c,d,e);
        var membership = new Membership { UserId=user.Id, OrganizationId=a.Id, RoleId=SystemRoles.SupervisorId };
        db.Memberships.AddRange(membership,
            new Membership { UserId=user.Id, OrganizationId=c.Id, RoleId=SystemRoles.SupervisorId },
            new Membership { UserId=user.Id, OrganizationId=d.Id, RoleId=SystemRoles.SupervisorId },
            new Membership { UserId=user.Id, OrganizationId=e.Id, RoleId=SystemRoles.CompanyId });
        await db.SaveChangesAsync();
        async Task<IResult> Read(string role, string subject="fixture-user")
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub",subject),new Claim("roles",role) },"fixture"));
            var http = new DefaultHttpContext();
            var result = await OrganizationPanelEndpoints.ListAsync(principal,http,db,CancellationToken.None);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            return result;
        }
        var rows = Assert.IsType<List<OrganizationPanelContext>>(((IValueHttpResult)await Read(SystemRoles.Supervisor)).Value);
        Assert.Equal(a.Id,Assert.Single(rows).OrganizationId);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(SystemRoles.SystemAdmin));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(SystemRoles.Supervisor,"unregistered"));
        membership.IsActive=false;
        await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(SystemRoles.Supervisor));
        membership.IsActive=true;
        user.IsActive=false;
        await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(SystemRoles.Supervisor));
    }
}
