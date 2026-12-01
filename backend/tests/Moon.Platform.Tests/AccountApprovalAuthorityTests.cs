using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AccountApprovalAuthorityTests
{
    [Theory]
    [InlineData(AccountApprovalTarget.CreativeHouseManager, "moon", "creative_house")]
    [InlineData(AccountApprovalTarget.OrganizationManager, "moon", "organization")]
    [InlineData(AccountApprovalTarget.CompanyRepresentative, "moon", null)]
    [InlineData(AccountApprovalTarget.StartupRepresentative, "aineh", null)]
    [InlineData(AccountApprovalTarget.InternalMoonUser, "moon", null)]
    [InlineData(AccountApprovalTarget.InternalCreativeHouseUser, "aineh", "creative_house")]
    [InlineData(AccountApprovalTarget.InternalOrganizationUser, "organization", "organization")]
    public void ApprovedMatrixIsExact(AccountApprovalTarget target, string panel, string? context)
        => Assert.Equal(new AccountApprovalRequirement(panel, context), AccountApprovalAuthority.Resolve(target));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8)]
    [InlineData(int.MaxValue)]
    public void UnknownCategoryHasNoAuthority(int target)
        => Assert.Null(AccountApprovalAuthority.Resolve((AccountApprovalTarget)target));

    [Fact]
    public void MatrixCoversOnlySevenBusinessAccountCategories()
        => Assert.Equal(7, Enum.GetValues<AccountApprovalTarget>().Length);
}

public sealed class AccountApprovalAdmissionTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync() { await using var db = Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db = Db(); await TestPostgresDatabase.DeleteAsync(db); }
    private static ClaimsPrincipal Caller(AppUser user, string role) =>
        new(new ClaimsIdentity([new Claim("sub", user.ExternalSubject), new Claim("roles", role)], "fixture"));

    private sealed class DisabledAccountProvider : IInternalUserAccountCreation
    {
        public Guid Subject { get; } = Guid.NewGuid();
        public bool Verified { get; set; }
        public bool LoseCreationResponse { get; set; }
        public int CreateCalls { get; private set; }
        public bool LoseActivationResponse { get; set; }
        public int ActivationCalls { get; private set; }
        public Func<Task>? CheckLocalAccount { get; set; }

        public Task<Guid?> CreateDisabledInternalUserAsync(string mobile, CancellationToken ct)
        {
            CreateCalls++;
            if (LoseCreationResponse) throw new HttpRequestException("Fixture lost creation response.");
            return Task.FromResult<Guid?>(Subject);
        }

        public Task<bool> IsDisabledInternalUserAsync(Guid subject, string mobile, CancellationToken ct)
        {
            Assert.Equal(Subject, subject);
            Assert.Equal("09123456789", mobile);
            return Task.FromResult(Verified);
        }

        public async Task<bool> ActivateInternalUserAsync(Guid subject, string mobile, AccountApprovalTarget target, CancellationToken ct)
        {
            Assert.Equal(Subject, subject);
            Assert.Equal("09123456789", mobile);
            Assert.Equal(AccountApprovalTarget.InternalCreativeHouseUser, target);
            ActivationCalls++;
            if (CheckLocalAccount is not null) await CheckLocalAccount();
            if (LoseActivationResponse) throw new HttpRequestException("Fixture lost activation response.");
            return true;
        }
    }

    [Fact]
    public async Task InternalUserDefinitionAndApprovalRequireCurrentScopeAndKeepTheAccountPending()
    {
        await using var db = Db();
        var moon = new AppUser { ExternalSubject = "internal-user-test-moon" };
        var houseManager = new AppUser { ExternalSubject = "internal-user-test-house" };
        var house = new Organization { Name = "House", Type = "creative_house", Status = "active" };
        db.Users.AddRange(moon, houseManager);
        db.Organizations.Add(house);
        db.Memberships.Add(new Membership
        {
            UserId = houseManager.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId
        });
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, houseManager);

        var central = Caller(moon, SystemRoles.SystemAdmin);
        var aineh = Caller(houseManager, SystemRoles.ProductOwner);
        var http = new DefaultHttpContext();
        var definition = new DefineInternalUser(Guid.NewGuid(), "09123456789");
        static int? Status(IResult result) => result is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult
            ? 403 : ((IStatusCodeHttpResult)result).StatusCode;
        async Task<int?> Define(string panel, Guid? org, ClaimsPrincipal caller, DefineInternalUser input) =>
            Status(await InternalUserRequestEndpoints.DefineAsync(panel, org, input, caller, http, db, default));
        async Task<int?> Approve(string panel, Guid? org, ClaimsPrincipal caller, ApproveInternalUser input) =>
            Status(await InternalUserRequestEndpoints.ApproveAsync(panel, org, definition.CommandId, input, caller, http, db, default));

        Assert.Equal(403, await Define("aineh", house.Id, central, definition));
        Assert.Equal(200, await Define("aineh", house.Id, aineh, definition));
        Assert.Equal(200, await Define("aineh", house.Id, aineh, definition));
        Assert.Equal(409, await Define("aineh", house.Id, aineh, definition with { Mobile = "09123456780" }));
        Assert.Equal(409, await Define("moon", null, central, definition with { CommandId = Guid.NewGuid() }));

        var approval = new ApproveInternalUser(Guid.NewGuid());
        Assert.Equal(404, await Approve("moon", null, central, approval));
        Assert.Equal(403, await Approve("aineh", house.Id, central, approval));
        Assert.Equal(200, await Approve("aineh", house.Id, aineh, approval));
        Assert.Equal(200, await Approve("aineh", house.Id, aineh, approval));
        Assert.Equal(409, await Approve("aineh", house.Id, aineh, new(Guid.NewGuid())));

        var request = await db.InternalUserRequests.AsNoTracking().SingleAsync();
        Assert.Equal(house.Id, request.OrganizationId);
        Assert.Equal(approval.CommandId, request.ApprovalCommandId);
        Assert.Equal(houseManager.ExternalSubject, request.ApprovedBy);
        Assert.Equal(2, await db.Users.CountAsync());
        Assert.Equal(1, await db.Memberships.CountAsync());

        var provider = new DisabledAccountProvider();
        async Task<int?> Provision(Guid id, ClaimsPrincipal caller) =>
            Status(await InternalUserRequestEndpoints.ProvisionDisabledAsync("aineh", house.Id, id,
                caller, http, db, provider, default));
        Assert.Equal(403, await Provision(definition.CommandId, central));
        Assert.Equal(0, provider.CreateCalls);
        Assert.Equal(409, await Provision(definition.CommandId, aineh));
        Assert.Equal(1, provider.CreateCalls);
        provider.Verified = true;
        Assert.Equal(200, await Provision(definition.CommandId, aineh));
        Assert.Equal(200, await Provision(definition.CommandId, aineh));
        Assert.Equal(1, provider.CreateCalls);
        var verified = await db.InternalUserRequests.AsNoTracking().SingleAsync();
        Assert.Equal(provider.Subject, verified.KeycloakSubject);
        Assert.NotNull(verified.DisabledAccountVerifiedAtUtc);

        var second = new DefineInternalUser(Guid.NewGuid(), "09123456780");
        Assert.Equal(200, await Define("aineh", house.Id, aineh, second));
        Assert.Equal(200, Status(await InternalUserRequestEndpoints.ApproveAsync("aineh", house.Id,
            second.CommandId, new(Guid.NewGuid()), aineh, http, db, default)));
        provider.LoseCreationResponse = true;
        Assert.Equal(503, await Provision(second.CommandId, aineh));
        Assert.Equal(409, await Provision(second.CommandId, aineh));
        Assert.Equal(2, provider.CreateCalls);
        Assert.Equal(2, await db.Users.CountAsync());
        Assert.Equal(1, await db.Memberships.CountAsync());

        async Task<int?> Activate(Guid id, ClaimsPrincipal caller) =>
            Status(await InternalUserRequestEndpoints.ActivateAsync("aineh", house.Id, id,
                caller, http, db, provider, default));
        Assert.Equal(403, await Activate(definition.CommandId, central));
        Assert.Equal(409, await Activate(second.CommandId, aineh));
        Assert.Equal(0, provider.ActivationCalls);
        provider.CheckLocalAccount = async () =>
        {
            await using var read = Db();
            var staged = await read.Users.SingleAsync(u => u.ExternalSubject == provider.Subject.ToString("D"));
            Assert.False(staged.IsActive);
            Assert.False(await read.Memberships.AnyAsync(m => m.UserId == staged.Id));
        };
        provider.LoseActivationResponse = true;
        Assert.Equal(503, await Activate(definition.CommandId, aineh));
        provider.LoseActivationResponse = false;
        Assert.Equal(200, await Activate(definition.CommandId, aineh));
        Assert.Equal(200, await Activate(definition.CommandId, aineh));
        Assert.Equal(2, provider.ActivationCalls);
        var activated = await db.Users.AsNoTracking().SingleAsync(u => u.ExternalSubject == provider.Subject.ToString("D"));
        Assert.True(activated.IsActive);
        var membership = await db.Memberships.AsNoTracking().SingleAsync(m => m.UserId == activated.Id);
        Assert.Equal(house.Id, membership.OrganizationId);
        Assert.Equal(SystemRoles.CreativeHouseUserId, membership.RoleId);
    }

    [Fact]
    public async Task MatrixRequiresActualManagerAndExactScope()
    {
        await using var db = Db();
        var moon = new AppUser { ExternalSubject = "approval-moon" };
        var houseManager = new AppUser { ExternalSubject = "approval-house" };
        var houseMember = new AppUser { ExternalSubject = "approval-house-member" };
        var orgManager = new AppUser { ExternalSubject = "approval-org" };
        var pendingManager = new AppUser { ExternalSubject = "approval-pending" };
        var house = new Organization { Name = "House", Type = "creative_house", Status = "active" };
        var org = new Organization { Name = "Organization A", Type = "emdad", Status = "active" };
        var other = new Organization { Name = "Organization B", Type = "supervisor", Status = "active" };
        db.Users.AddRange(moon, houseManager, houseMember, orgManager, pendingManager);
        db.Organizations.AddRange(house, org, other);
        db.Memberships.AddRange(
            new Membership { UserId = houseManager.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId },
            new Membership { UserId = houseMember.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId },
            new Membership { UserId = orgManager.Id, OrganizationId = org.Id, RoleId = SystemRoles.SupervisorId },
            new Membership { UserId = pendingManager.Id, OrganizationId = other.Id, RoleId = SystemRoles.SupervisorId });
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, "aineh", house.Id, houseManager);
        await PrincipalAcceptanceFixture.AcceptAsync(db, PrincipalDesignationHistory.OrganizationScope(org.Id), org.Id, orgManager);
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey = PrincipalDesignationHistory.OrganizationScope(other.Id), OrganizationId = other.Id,
            Revision = 1, Kind = PrincipalDesignationKinds.Appointed, TargetUserId = pendingManager.Id,
            TargetSubject = pendingManager.ExternalSubject, ActorSubject = moon.ExternalSubject,
            EvidenceRef = "fixture-only", CorrelationId = Guid.NewGuid().ToString(), OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        var service = new AccountApprovalAdmission(db);
        var central = Caller(moon, SystemRoles.SystemAdmin);
        var aineh = Caller(houseManager, SystemRoles.ProductOwner);
        var member = Caller(houseMember, SystemRoles.ProductOwner);
        var organization = Caller(orgManager, SystemRoles.Supervisor);
        var pending = Caller(pendingManager, SystemRoles.Supervisor);
        Assert.Equal("transaction_required", (await service.AuthorizeAsync(central, AccountApprovalTarget.InternalMoonUser, null)).Code);
        await using var tx = await db.Database.BeginTransactionAsync();
        async Task<bool> Allowed(ClaimsPrincipal caller, AccountApprovalTarget target, Guid? context = null) =>
            (await service.AuthorizeAsync(caller, target, context)).Allowed;

        Assert.True(await Allowed(central, AccountApprovalTarget.CreativeHouseManager, house.Id));
        Assert.True(await Allowed(central, AccountApprovalTarget.OrganizationManager, org.Id));
        Assert.True(await Allowed(central, AccountApprovalTarget.CompanyRepresentative));
        Assert.True(await Allowed(central, AccountApprovalTarget.InternalMoonUser));
        Assert.True(await Allowed(aineh, AccountApprovalTarget.StartupRepresentative));
        Assert.True(await Allowed(aineh, AccountApprovalTarget.InternalCreativeHouseUser, house.Id));
        Assert.True(await Allowed(organization, AccountApprovalTarget.InternalOrganizationUser, org.Id));

        Assert.False(await Allowed(central, AccountApprovalTarget.StartupRepresentative));
        Assert.False(await Allowed(central, AccountApprovalTarget.InternalCreativeHouseUser, house.Id));
        Assert.False(await Allowed(central, AccountApprovalTarget.InternalOrganizationUser, org.Id));
        Assert.False(await Allowed(aineh, AccountApprovalTarget.CompanyRepresentative));
        Assert.False(await Allowed(aineh, AccountApprovalTarget.CreativeHouseManager, house.Id));
        Assert.False(await Allowed(member, AccountApprovalTarget.StartupRepresentative));
        Assert.False(await Allowed(member, AccountApprovalTarget.InternalCreativeHouseUser, house.Id));
        Assert.False(await Allowed(organization, AccountApprovalTarget.InternalOrganizationUser, other.Id));
        Assert.False(await Allowed(pending, AccountApprovalTarget.InternalOrganizationUser, other.Id));
        Assert.False(await Allowed(central, AccountApprovalTarget.CreativeHouseManager, org.Id));
        Assert.False(await Allowed(central, AccountApprovalTarget.OrganizationManager, house.Id));
        Assert.False(await Allowed(central, AccountApprovalTarget.CompanyRepresentative, house.Id));
        Assert.False(await Allowed(central, AccountApprovalTarget.OrganizationManager, Guid.Empty));
        Assert.False(await Allowed(central, (AccountApprovalTarget)0));
        Assert.False(await Allowed(Caller(moon, SystemRoles.Finance), AccountApprovalTarget.InternalMoonUser));
        Assert.False(await Allowed(Caller(houseManager, SystemRoles.Evaluator), AccountApprovalTarget.StartupRepresentative));

        // Current active state is checked even when an older valid role token
        // and accepted designation exist.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.users SET \"IsActive\"=false WHERE \"Id\"={houseManager.Id}");
        Assert.False(await Allowed(aineh, AccountApprovalTarget.StartupRepresentative));
        Assert.Empty(await db.DelegatedCapabilityEvents.AsNoTracking().ToListAsync());
        Assert.Equal(5, await db.PrincipalDesignationEvents.CountAsync());
        await tx.RollbackAsync();
    }
}
