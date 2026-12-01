using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehManagerReconciliationTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync() { await using var db = Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db = Db(); await TestPostgresDatabase.DeleteAsync(db); }
    private static ClaimsPrincipal Caller(AppUser u, string role) =>
        new(new ClaimsIdentity([new Claim("sub", u.ExternalSubject), new Claim("roles", role)], "fixture"));
    private sealed class Readback(string actor, string target) : IExistingAinehManagerRoleReadback
    {
        public bool Ready { get; set; }
        public bool ActorReady { get; set; } = true;
        public Task<bool> IsActiveMoonAdminAsync(string subject, CancellationToken ct) =>
            Task.FromResult(ActorReady && subject == actor);
        public Task<bool> VerifyExistingAinehManagerRoleAsync(string subject, CancellationToken ct) =>
            Task.FromResult(Ready && subject == target);
    }
    private static int? Status(IResult r) => r is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult
        ? 403 : ((IStatusCodeHttpResult)r).StatusCode;

    [Fact]
    public async Task ExplicitConversionPreservesMembershipAndCannotAppointOrReplayAsAnotherActor()
    {
        await using var db = Db();
        var house = new Organization { Name = "Aineh", Type = "creative_house", Status = "active" };
        var actor = new AppUser { ExternalSubject = Guid.NewGuid().ToString("D") };
        var user = new AppUser { ExternalSubject = Guid.NewGuid().ToString("D") };
        var member = new Membership { UserId = user.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId };
        db.Users.AddRange(actor, user); db.Organizations.Add(house); db.Memberships.Add(member);
        await db.SaveChangesAsync();
        var request = new ReconcileAinehManagerMembership(house.Id, user.Id, member.Id, Guid.NewGuid());
        var readback = new Readback(actor.ExternalSubject, user.ExternalSubject);
        async Task<int?> Execute(ClaimsPrincipal caller, ReconcileAinehManagerMembership cmd) =>
            Status(await AinehManagerReconciliationEndpoints.ReconcileAsync(cmd, caller,
                new DefaultHttpContext(), db, readback, default));
        var central = Caller(actor, SystemRoles.SystemAdmin);
        Assert.Equal(403, await Execute(Caller(user, SystemRoles.ProductOwner), request));
        readback.ActorReady = false;
        Assert.Equal(403, await Execute(central, request));
        readback.ActorReady = true;
        Assert.Equal(409, await Execute(central, request));
        Assert.Equal(SystemRoles.ProductOwnerId, (await db.Memberships.AsNoTracking().SingleAsync()).RoleId);
        readback.Ready = true;
        Assert.Equal(409, await Execute(central, request with { MembershipId = Guid.NewGuid() }));
        Assert.Equal(200, await Execute(central, request));
        Assert.Equal(200, await Execute(central, request));
        Assert.Equal(409, await Execute(central, request with { CommandId = Guid.NewGuid() }));
        var migrated = await db.Memberships.AsNoTracking().SingleAsync();
        Assert.Equal(member.Id, migrated.Id);
        Assert.Equal(user.Id, migrated.UserId);
        Assert.Equal(SystemRoles.CreativeHouseManagerId, migrated.RoleId);
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
        Assert.Empty(await db.DelegatedCapabilityEvents.ToListAsync());
        Assert.Single(await db.AuditEvents.AsNoTracking().Where(e =>
            e.Action == "identity.aineh.manager_membership_reconciled").ToListAsync());
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var access = new ScopedCapabilityService(db);
            Assert.False((await access.AuthorizeAsync(Caller(user, AccountRoleContract.CreativeHouseManager),
                "aineh", house.Id, PrincipalCapabilityBoundary.ManageSubordinateAccess)).Allowed);
            Assert.False((await access.AuthorizeAsync(Caller(user, SystemRoles.ProductOwner),
                "aineh", house.Id, PrincipalCapabilityBoundary.ManageSubordinateAccess)).Allowed);
        }
        var admin = new AdminAccessService(db, new AuditWriter(db));
        Assert.Null(await admin.GrantMembershipAsync(user.Id, house.Id, SystemRoles.ProductOwner,
            actor.ExternalSubject, Guid.NewGuid().ToString("D"), null));
    }
}
