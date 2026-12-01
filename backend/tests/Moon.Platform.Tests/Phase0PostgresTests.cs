using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Authorization;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class Phase0PostgresTests : IAsyncLifetime
{
    private readonly string _connectionString = TestPostgresDatabase.CreateConnectionString();

    public async Task InitializeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDbContext();
        await TestPostgresDatabase.DeleteAsync(db);
    }

    [Fact]
    public async Task Migration_roles_organization_access_and_append_only_audit_are_enforced()
    {
        await using var db = CreateDbContext();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(13, await db.Roles.CountAsync());
        Assert.Empty(await db.Memberships.ToListAsync());
        foreach (var role in SystemRoles.Seed().Where(r => AccountRoleContract.IsStagedRole(r.Code)))
        {
            var persisted = await db.Roles.AsNoTracking().SingleAsync(r => r.Id == role.Id);
            Assert.Equal(role.Code, persisted.Code);
            Assert.Equal(role.Name, persisted.Name);
        }

        var organization = new Organization
        {
            Name = "Moon Test Organization",
            Type = "company"
        };
        var user = new AppUser
        {
            ExternalSubject = "phase0-test-subject",
            DisplayName = "Phase 0 Test User"
        };
        var membership = new Membership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            RoleId = SystemRoles.CompanyId
        };

        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Memberships.Add(membership);
        await db.SaveChangesAsync();

        var access = new OrganizationAccessService(db);
        Assert.True(await access.IsMemberAsync(user.ExternalSubject, organization.Id));
        Assert.False(await access.IsMemberAsync(user.ExternalSubject, Guid.NewGuid()));

        var writer = new AuditWriter(db);
        var auditId = await writer.AppendAsync(new AuditWriteRequest(
            user.ExternalSubject,
            "organization.access.tested",
            "organization",
            organization.Id.ToString(),
            "phase0-integration-test",
            organization.Id.ToString()));

        var auditEvent = await db.AuditEvents.SingleAsync(x => x.Id == auditId);
        auditEvent.Action = "mutated";

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Identity_sync_upserts_user_returns_memberships_and_does_not_reactivate_disabled_user()
    {
        await using var db = CreateDbContext();
        var writer = new AuditWriter(db);
        var sync = new IdentitySyncService(db, writer);

        var organization = new Organization { Name = "Identity Sync Org", Type = "startup" };
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        var principal = TestPrincipal("sync-user-subject", "Sync User", SystemRoles.Startup);
        var first = await sync.SyncAsync(principal, "sync-create", "127.0.0.1");
        Assert.True(first.IsActive);
        Assert.Equal("Sync User", first.DisplayName);
        Assert.Single(await db.Users.Where(x => x.ExternalSubject == "sync-user-subject").ToListAsync());

        db.Memberships.Add(new Membership
        {
            UserId = first.UserId,
            OrganizationId = organization.Id,
            RoleId = SystemRoles.StartupId
        });
        await db.SaveChangesAsync();

        var current = await sync.GetCurrentAsync(principal);
        Assert.NotNull(current);
        Assert.Single(current!.Memberships);
        Assert.Equal(SystemRoles.Startup, current.Memberships[0].RoleCode);

        var stored = await db.Users.SingleAsync(x => x.Id == first.UserId);
        stored.IsActive = false;
        await db.SaveChangesAsync();

        var disabled = await sync.SyncAsync(principal, "sync-disabled", "127.0.0.1");
        Assert.False(disabled.IsActive);
        Assert.False((await db.Users.SingleAsync(x => x.Id == first.UserId)).IsActive);

        Assert.Contains(await db.AuditEvents.ToListAsync(), x => x.Action == "identity.user.created");
        Assert.Contains(await db.AuditEvents.ToListAsync(), x => x.Action == "identity.user.synced");
    }

    [Fact]
    public async Task System_admin_can_manage_organizations_memberships_and_user_status_with_audit()
    {
        await using var db = CreateDbContext();
        var writer = new AuditWriter(db);
        var admin = new AdminAccessService(db, writer);

        var actor = new AppUser
        {
            ExternalSubject = "admin-subject",
            DisplayName = "System Admin"
        };
        var target = new AppUser
        {
            ExternalSubject = "target-subject",
            DisplayName = "Target User"
        };
        db.Users.AddRange(actor, target);
        await db.SaveChangesAsync();

        var organization = await admin.CreateOrganizationAsync(
            "Admin Managed Organization",
            "supervisor",
            actor.ExternalSubject,
            "admin-create-org",
            "127.0.0.1");

        var membership = await admin.GrantMembershipAsync(
            target.Id,
            organization.OrganizationId,
            SystemRoles.Supervisor,
            actor.ExternalSubject,
            "admin-grant-membership",
            "127.0.0.1");

        Assert.NotNull(membership);
        Assert.True(membership!.IsActive);
        Assert.Equal(SystemRoles.Supervisor, membership.RoleCode);

        var users = await admin.ListUsersAsync();
        var listedTarget = Assert.Single(users, x => x.UserId == target.Id);
        Assert.Single(listedTarget.Memberships);

        var roles = await admin.ListRolesAsync();
        Assert.Equal(7, roles.Count);
        Assert.DoesNotContain(roles, x => x.Code == SystemRoles.Auditor);
        Assert.Contains(roles, x => x.Code == SystemRoles.Supervisor && x.ActiveMemberCount == 1);

        Assert.True(await admin.SetMembershipActiveAsync(
            membership.MembershipId,
            false,
            actor.ExternalSubject,
            "admin-disable-membership",
            "127.0.0.1"));

        Assert.True(await admin.SetUserActiveAsync(
            target.Id,
            false,
            actor.ExternalSubject,
            "admin-disable-user",
            "127.0.0.1"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.SetUserActiveAsync(
            actor.Id,
            false,
            actor.ExternalSubject,
            "admin-self-disable",
            "127.0.0.1"));

        Assert.True(await admin.SetOrganizationStatusAsync(
            organization.OrganizationId,
            "inactive",
            actor.ExternalSubject,
            "admin-disable-org",
            "127.0.0.1"));

        var auditActions = await db.AuditEvents.Select(x => x.Action).ToListAsync();
        Assert.Contains("identity.organization.created", auditActions);
        Assert.Contains("identity.membership.created", auditActions);
        Assert.Contains("identity.membership.deactivated", auditActions);
        Assert.Contains("identity.user.deactivated", auditActions);
        Assert.Contains("identity.organization.deactivated", auditActions);
    }

    [Fact]
    public async Task Generic_admin_cannot_bypass_single_user_registration_or_reactivate_legacy_memberships()
    {
        await using var db = CreateDbContext();
        var admin = new AdminAccessService(db, new AuditWriter(db));
        var first = new AppUser { ExternalSubject = "fixture-first" };
        var second = new AppUser { ExternalSubject = "fixture-second", IsActive = false };
        var company = new Organization { Name = "Company", Type = "company" };
        var startup = new Organization { Name = "Startup", Type = "startup" };
        var org = new Organization { Name = "Organization", Type = "supervisor" };
        var pending = new Organization { Name = "Pending company", Type = "company", Status = "pending_activation" };
        db.Users.AddRange(first,second); db.Organizations.AddRange(company,startup,org,pending);
        var old = new Membership { UserId = second.Id, OrganizationId = company.Id, RoleId = SystemRoles.CompanyId, IsActive = false };
        var existing = new Membership { UserId = first.Id, OrganizationId = company.Id, RoleId = SystemRoles.CompanyId };
        var wrong = new Membership { UserId = first.Id, OrganizationId = org.Id, RoleId = SystemRoles.StartupId, IsActive = false };
        db.Memberships.AddRange(old,existing,wrong);
        await db.SaveChangesAsync();
        foreach (var type in new[] { "company", "startup", "fund_manager" })
            await Assert.ThrowsAsync<ArgumentException>(() => admin.CreateOrganizationAsync("Denied",type,"admin","create",null));
        Assert.Null(await admin.GrantMembershipAsync(first.Id,company.Id,SystemRoles.Company,"admin","grant-company",null));
        Assert.Null(await admin.GrantMembershipAsync(first.Id,startup.Id,SystemRoles.Startup,"admin","grant-startup",null));
        Assert.Null(await admin.GrantMembershipAsync(first.Id,org.Id,SystemRoles.ProductOwner,"admin","wrong-role",null));
        Assert.Null(await admin.GrantMembershipAsync(first.Id,org.Id,SystemRoles.SystemAdmin,"admin","escalate",null));
        Assert.False(await admin.SetMembershipActiveAsync(old.Id,true,"admin","activate-old",null));
        Assert.False(await admin.SetMembershipActiveAsync(wrong.Id,true,"admin","activate-wrong",null));
        Assert.False(await admin.SetUserActiveAsync(second.Id,true,"admin","enable-user",null));
        Assert.False(await admin.SetOrganizationStatusAsync(pending.Id,"active","admin","enable-org",null));
        Assert.False(await admin.SetOrganizationStatusAsync(pending.Id,"inactive","admin","disable-pending",null));
        Assert.Equal(1,await db.Memberships.CountAsync(x=>x.OrganizationId==company.Id&&x.IsActive));
        Assert.True(await admin.SetMembershipActiveAsync(existing.Id,false,"admin","revoke",null));
        Assert.False(await admin.SetMembershipActiveAsync(existing.Id,true,"admin","regrant",null));
        Assert.False(PanelMembershipAdmission.AllowsGenericRoleCode("company",SystemRoles.Company));
        Assert.False(PanelMembershipAdmission.AllowsGenericRoleCode("startup",SystemRoles.Startup));
        Assert.False(PanelMembershipAdmission.AllowsGenericRoleCode("fund_manager",SystemRoles.Finance));
        Assert.False(PanelMembershipAdmission.AllowsGenericGrant("supervisor",SystemRoles.ProductOwnerId,SystemRoles.Supervisor));
        Assert.True(PanelMembershipAdmission.AllowsGenericGrant("supervisor",SystemRoles.SupervisorId,SystemRoles.Supervisor));
    }

    [Fact]
    public async Task Retired_auditor_is_not_assignable_or_effective_but_historical_rows_are_preserved()
    {
        await using var db = CreateDbContext();
        var writer = new AuditWriter(db);
        var admin = new AdminAccessService(db, writer);
        var organization = new Organization { Name = "Legacy org", Type = "company", Status = "active" };
        var user = new AppUser { ExternalSubject = "legacy-auditor" };
        db.Organizations.Add(organization);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var legacy = new Membership
        {
            UserId = user.Id, OrganizationId = organization.Id, RoleId = SystemRoles.AuditorId, IsActive = false
        };
        db.Memberships.Add(legacy);
        await db.SaveChangesAsync();
        Assert.NotNull(await db.Roles.FindAsync(SystemRoles.AuditorId));
        Assert.Null(await admin.GrantMembershipAsync(user.Id, organization.Id, SystemRoles.Auditor, "admin", "grant-denied", null));
        Assert.False(await admin.SetMembershipActiveAsync(legacy.Id, true, "admin", "activate-denied", null));
        Assert.False(await new OrganizationAccessService(db).IsMemberAsync(user.ExternalSubject, organization.Id));
        var identity = await new IdentitySyncService(db, writer).GetCurrentAsync(
            TestPrincipal(user.ExternalSubject, "Legacy", SystemRoles.Auditor));
        Assert.NotNull(identity);
        Assert.Empty(identity!.IdentityRoles);
        Assert.Empty(identity.Memberships);
        Assert.Contains((await admin.GetUserAsync(user.Id))!.Memberships, x => x.MembershipId == legacy.Id && !x.IsActive);
        legacy.IsActive = true;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ConcurrentActiveCompanyOrStartupRoleMembershipsHaveOneWinner()
    {
        await using var db=CreateDbContext();
        foreach(var (type,role) in new[] { ("company",SystemRoles.CompanyId),("startup",SystemRoles.StartupId) })
        {
            var org=new Organization {Name=type,Type=type};
            var first=new AppUser {ExternalSubject=type+"-first"};
            var second=new AppUser {ExternalSubject=type+"-second"};
            db.Organizations.Add(org);db.Users.AddRange(first,second);await db.SaveChangesAsync();
            async Task<bool> Insert(Guid user)
            {
                await using var writer=CreateDbContext();
                writer.Memberships.Add(new Membership {OrganizationId=org.Id,UserId=user,RoleId=role});
                try {await writer.SaveChangesAsync();return true;}
                catch(DbUpdateException e) when(e.InnerException is Npgsql.PostgresException {SqlState:"23505",ConstraintName:"ux_memberships_single_panel_role"}) {return false;}
            }
            var outcomes=await Task.WhenAll(Insert(first.Id),Insert(second.Id));
            Assert.Single(outcomes, x => x);
            Assert.Equal(1,await db.Memberships.CountAsync(x=>x.OrganizationId==org.Id&&x.IsActive));
            var loser=outcomes[0]?second.Id:first.Id;
            var historical=new Membership {OrganizationId=org.Id,UserId=loser,RoleId=role,IsActive=false};
            db.Memberships.Add(historical);await db.SaveChangesAsync();
            historical.IsActive=true;
            await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
            db.ChangeTracker.Clear();
        }
    }

    private static System.Security.Claims.ClaimsPrincipal TestPrincipal(
        string subject,
        string name,
        params string[] roles)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new("sub", subject),
            new("name", name),
            new("preferred_username", name)
        };
        claims.AddRange(roles.Select(role => new System.Security.Claims.Claim("roles", role)));
        var identity = new System.Security.Claims.ClaimsIdentity(claims, "test", "preferred_username", "roles");
        return new System.Security.Claims.ClaimsPrincipal(identity);
    }

    private MoonDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<MoonDbContext>()
            .UseNpgsql(_connectionString)
            .Options;

        return new MoonDbContext(options);
    }
}
