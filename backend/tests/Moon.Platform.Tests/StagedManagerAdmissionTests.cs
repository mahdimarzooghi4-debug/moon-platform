using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class StagedManagerAdmissionTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync() { await using var db = Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db = Db(); await TestPostgresDatabase.DeleteAsync(db); }
    private static ClaimsPrincipal Caller(AppUser user, params string[] roles) =>
        new(new ClaimsIdentity(new[] { new Claim("sub", user.ExternalSubject) }
            .Concat(roles.Select(r => new Claim("roles", r))), "fixture", "name", "roles"));

    [Fact]
    public async Task NewManagerRequiresExactMembershipAcceptedDesignationAndUnmixedToken()
    {
        await using var db = Db();
        var house = new Organization { Name = "Aineh", Type = "creative_house", Status = "active" };
        var org = new Organization { Name = "Organization", Type = "emdad", Status = "active" };
        var other = new Organization { Name = "Other", Type = "supervisor", Status = "active" };
        var manager = new AppUser { ExternalSubject = "staged-aineh-manager" };
        var unaccepted = new AppUser { ExternalSubject = "staged-unaccepted" };
        var worker = new AppUser { ExternalSubject = "staged-worker" };
        var organizationManager = new AppUser { ExternalSubject = "staged-org-manager" };
        var moon = new AppUser { ExternalSubject = "staged-central" };
        var managerMembership = new Membership { UserId = manager.Id, OrganizationId = house.Id,
            RoleId = SystemRoles.CreativeHouseManagerId };
        db.Organizations.AddRange(house, org, other);
        db.Users.AddRange(manager, unaccepted, worker, organizationManager, moon);
        db.Memberships.AddRange(managerMembership,
            new Membership { UserId = unaccepted.Id, OrganizationId = house.Id, RoleId = SystemRoles.CreativeHouseManagerId },
            new Membership { UserId = worker.Id, OrganizationId = house.Id, RoleId = SystemRoles.CreativeHouseUserId },
            new Membership { UserId = organizationManager.Id, OrganizationId = org.Id, RoleId = SystemRoles.OrganizationManagerId });
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, manager);
        await PrincipalAcceptanceFixture.AcceptAsync(db, PrincipalDesignationHistory.OrganizationScope(org.Id), org.Id, organizationManager);
        // Even a historical accepted event must not give an internal-role
        // claim manager admission. The current role and context are required.
        var service = new ScopedCapabilityService(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        async Task<string> Check(ClaimsPrincipal caller, string scope, Guid? id, string op = PrincipalCapabilityBoundary.ManageSubordinateAccess)
            => (await service.AuthorizeAsync(caller, scope, id, op)).Code;
        var managerClaim = Caller(manager, AccountRoleContract.CreativeHouseManager, "offline_access");
        var orgClaim = Caller(organizationManager, AccountRoleContract.OrganizationManager);
        Assert.Equal("allowed", await Check(managerClaim, "aineh", house.Id));
        Assert.Equal("allowed", await Check(orgClaim, PrincipalDesignationHistory.OrganizationScope(org.Id), org.Id));
        Assert.Equal("principal_required", await Check(Caller(unaccepted, AccountRoleContract.CreativeHouseManager),
            "aineh", house.Id, "project.stop"));
        Assert.Equal("authority_required", await Check(Caller(worker, AccountRoleContract.CreativeHouseUser),
            "aineh", house.Id));
        Assert.Equal("scope_membership_required", await Check(Caller(worker, AccountRoleContract.CreativeHouseManager),
            "aineh", house.Id));
        Assert.Equal("authority_required", await Check(Caller(manager, AccountRoleContract.CreativeHouseManager, SystemRoles.ProductOwner),
            "aineh", house.Id));
        Assert.Equal("role_reconciliation_required", await Check(Caller(manager, SystemRoles.ProductOwner), "aineh", house.Id));
        Assert.Equal("scope_membership_required", await Check(orgClaim, PrincipalDesignationHistory.OrganizationScope(other.Id), other.Id));
        Assert.Equal("authority_required", await Check(Caller(moon, SystemRoles.SystemAdmin, AccountRoleContract.MoonInternalUser),
            "moon", null));
        Assert.Equal("allowed", await Check(Caller(moon, SystemRoles.SystemAdmin), "moon", null));
        Assert.True((await new AccountApprovalAdmission(db).AuthorizeAsync(managerClaim,
            AccountApprovalTarget.StartupRepresentative, null)).Allowed);

        db.Memberships.Add(new Membership { UserId = manager.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId });
        await db.SaveChangesAsync();
        Assert.Equal("scope_membership_required", await Check(managerClaim, "aineh", house.Id));
        Assert.Equal("role_reconciliation_required", await Check(Caller(manager, SystemRoles.ProductOwner), "aineh", house.Id));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.memberships SET \"IsActive\"=false WHERE \"Id\"={managerMembership.Id}");
        Assert.Equal("scope_membership_required", await Check(managerClaim, "aineh", house.Id));
        await tx.RollbackAsync();
    }
}
