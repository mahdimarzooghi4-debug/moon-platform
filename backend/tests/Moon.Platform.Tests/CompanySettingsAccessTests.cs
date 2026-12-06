using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.CompanyRegistration;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class CompanySettingsAccessTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync() { await using var db = Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db = Db(); await TestPostgresDatabase.DeleteAsync(db); }
    private static ClaimsPrincipal Caller(AppUser u, string role) => new(new ClaimsIdentity(
        [new Claim("sub", u.ExternalSubject), new Claim("roles", role)], "fixture"));
    private static int? Status(IResult result) => result is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult
        ? 403 : ((IStatusCodeHttpResult)result).StatusCode;

    [Fact]
    public async Task PublicDiagnosticAndReadOnlyProfilePreserveCompanyScope()
    {
        await using var db = Db();
        var company = new Organization { Name = "Fixture", Type = "company", Status = "active" };
        var user = new AppUser { ExternalSubject = "company-fixture" };
        var other = new AppUser { ExternalSubject = "other-fixture" };
        db.Organizations.Add(company); db.Users.AddRange(user, other);
        db.Memberships.Add(new Membership { OrganizationId = company.Id, UserId = user.Id, RoleId = SystemRoles.CompanyId });
        var application = CompanyApprovalTests.Application();
        application.ActivatedOrganizationId = company.Id; application.ActivationSubject = user.ExternalSubject;
        application.Status = "approved"; db.CompanyApplications.Add(application);
        await db.SaveChangesAsync();
        async Task<string?> Diagnostic(AppUser actor, string role)
        {
            var result = await CompanyReceiptEndpoints.AccessStatusAsync(Caller(actor, role), new DefaultHttpContext(), db, default);
            Assert.Equal(200, Status(result));
            return JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value).GetProperty("code").GetString();
        }
        Assert.Equal("company_token_role_missing", await Diagnostic(user, "startup"));
        Assert.Equal("allowed", await Diagnostic(user, SystemRoles.Company));
        ClaimsPrincipal StandardRealmCaller(AppUser actor)
        {
            var caller = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", actor.ExternalSubject), new Claim("azp", "moon-web"),
                 new Claim("realm_access", "{\"roles\":[\"company\"]}")], "fixture"));
            CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(caller);
            return caller;
        }
        Assert.Equal(200, Status(await CompanySettingsEndpoints.ReadAsync(StandardRealmCaller(user), new DefaultHttpContext(), db, default)));
        Assert.Equal(403, Status(await CompanySettingsEndpoints.ReadAsync(StandardRealmCaller(other), new DefaultHttpContext(), db, default)));
        Assert.Equal(403, Status(await CompanySettingsEndpoints.ReadAsync(Caller(user, "startup"), new DefaultHttpContext(), db, default)));

        Assert.Equal("company_membership_unverified", await Diagnostic(other, SystemRoles.Company));
        Assert.Equal(403, Status(await CompanySettingsEndpoints.ReadAsync(Caller(other, SystemRoles.Company), new DefaultHttpContext(), db, default)));
        var profile = await CompanySettingsEndpoints.ReadAsync(Caller(user, SystemRoles.Company), new DefaultHttpContext(), db, default);
        Assert.Equal(200, Status(profile));
        var json = JsonSerializer.SerializeToElement(((IValueHttpResult)profile).Value);
        Assert.Equal(application.Name, json.GetProperty("profile").GetProperty("Name").GetString());
        Assert.False(json.GetProperty("profile").TryGetProperty("Id", out _));
        db.Memberships.Add(new Membership { OrganizationId = company.Id, UserId = other.Id, RoleId = SystemRoles.CompanyId });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var pg = Assert.IsType<Npgsql.PostgresException>(duplicate.InnerException);
        Assert.Equal(Npgsql.PostgresErrorCodes.UniqueViolation, pg.SqlState);
        Assert.Equal("ux_memberships_single_panel_role", pg.ConstraintName);
        db.ChangeTracker.Clear();
        Assert.Equal("allowed", await Diagnostic(user, SystemRoles.Company));
        Assert.Equal(403, Status(await CompanyReceiptEndpoints.ListAsync(1, Caller(other, SystemRoles.Company), new DefaultHttpContext(), db, default)));
        Assert.Equal(403, Status(await CompanySettingsEndpoints.ReadAsync(Caller(other, SystemRoles.Company), new DefaultHttpContext(), db, default)));
    }
}
