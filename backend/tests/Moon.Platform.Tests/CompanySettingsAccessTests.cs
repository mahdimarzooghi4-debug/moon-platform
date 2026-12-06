using System.Security.Claims;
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
    public async Task AccessDiagnosticDoesNotRelaxCompanyScopeAndUnauthorisedReviewCannotChangeAccount()
    {
        await using var db = Db();
        var company = new Organization { Name = "Fixture", Type = "company", Status = "active" };
        var user = new AppUser { ExternalSubject = "company-fixture" };
        var other = new AppUser { ExternalSubject = "other-fixture" };
        db.Organizations.Add(company); db.Users.AddRange(user, other);
        db.Memberships.Add(new Membership { OrganizationId = company.Id, UserId = user.Id, RoleId = SystemRoles.CompanyId });
        await db.SaveChangesAsync();
        Assert.Equal("company_token_role_missing", (await CompanyReceiptEndpoints.InspectCompanyAsync(db, Caller(user, "startup"), default)).Code);
        Assert.Equal("allowed", (await CompanyReceiptEndpoints.InspectCompanyAsync(db, Caller(user, SystemRoles.Company), default)).Code);
        Assert.Equal("company_membership_unverified", (await CompanyReceiptEndpoints.InspectCompanyAsync(db, Caller(other, SystemRoles.Company), default)).Code);
        var id = Guid.NewGuid();
        db.Set<CompanyRepresentativeChange>().Add(new CompanyRepresentativeChange { Id = id, CompanyId = company.Id,
            RequestedBySubject = user.ExternalSubject, FirstName = "New", LastName = "Person", NationalId = "0123456789",
            Mobile = "09123456789", Position = "Representative", Reason = "Fixture", RepresentativeLetter = "%PDF-"u8.ToArray() });
        await db.SaveChangesAsync();
        Assert.Equal(403, Status(await CompanySettingsEndpoints.ReviewAsync(id, new(Guid.NewGuid(), "approve_documents", "Review"),
            Caller(user, SystemRoles.Company), new DefaultHttpContext(), db, default)));
        Assert.Equal("submitted", (await db.Set<CompanyRepresentativeChange>().AsNoTracking().SingleAsync()).Status);
        db.Memberships.Add(new Membership { OrganizationId = company.Id, UserId = other.Id, RoleId = SystemRoles.CompanyId });
        await db.SaveChangesAsync();
        Assert.Equal("company_single_account_conflict", (await CompanyReceiptEndpoints.InspectCompanyAsync(db, Caller(user, SystemRoles.Company), default)).Code);
        Assert.Equal(403, Status(await CompanyReceiptEndpoints.ListAsync(1, Caller(user, SystemRoles.Company), new DefaultHttpContext(), db, default)));
    }
}
