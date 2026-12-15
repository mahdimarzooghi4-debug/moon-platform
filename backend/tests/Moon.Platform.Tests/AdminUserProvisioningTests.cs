using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.AdminManagement;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AdminUserProvisioningTests : IAsyncLifetime
{
    private readonly string connection = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only";
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);

    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Db();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task LostCreateAndEnableAcknowledgementsRecoverUsingTheSameRequestId()
    {
        await using var db = Db();
        var organization = await CreateOrganizationAsync(db);
        var handler = new FakeKeycloakHandler
        {
            LoseCreateAcknowledgementOnce = true,
            FailNextUserLookupOnce = true,
            LoseEnableAcknowledgementOnce = true
        };
        var service = CreateService(db, handler);
        var request = Request(organization);
        var actor = Guid.NewGuid().ToString("D");

        var first = await service.ProvisionAsync(request, actor, "trace-first", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Pending, first.Outcome);
        Assert.Equal(1, handler.CreateCount);
        Assert.Empty(await db.Users.AsNoTracking().ToListAsync());
        var pending = await db.AdminUserProvisioningRequests.AsNoTracking().SingleAsync();
        Assert.Equal("PENDING", pending.Status);
        Assert.Null(pending.KeycloakSubject);

        var second = await service.ProvisionAsync(request, actor, "trace-retry", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Active, second.Outcome);
        Assert.Equal(request.RequestId, second.RequestId);
        Assert.NotNull(second.UserId);
        Assert.Equal(2, handler.CreateCount);
        Assert.Single(await db.Users.AsNoTracking().ToListAsync());
        var membership = await db.Memberships.AsNoTracking().SingleAsync();
        Assert.True(membership.IsActive);
        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.True(user.IsActive);
        var completed = await db.AdminUserProvisioningRequests.AsNoTracking().SingleAsync();
        Assert.Equal("ACTIVE", completed.Status);
        Assert.Equal(handler.Account!.Id.ToString("D"), completed.KeycloakSubject);
        Assert.Equal(user.Id, completed.UserId);
        Assert.True(handler.Account.Enabled);
        Assert.Equal(1, handler.EnableCount);
        Assert.Equal(3, await db.AuditEvents.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task ReusingRequestIdWithChangedPayloadIsRejectedBeforeAnotherKeycloakWrite()
    {
        await using var db = Db();
        var organization = await CreateOrganizationAsync(db);
        var handler = new FakeKeycloakHandler
        {
            LoseCreateAcknowledgementOnce = true,
            FailNextUserLookupOnce = true
        };
        var service = CreateService(db, handler);
        var request = Request(organization);
        var actor = Guid.NewGuid().ToString("D");

        var first = await service.ProvisionAsync(request, actor, "trace-first", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Pending, first.Outcome);

        var changed = request with { Email = "changed@example.org" };
        var retry = await service.ProvisionAsync(changed, actor, "trace-changed", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Conflict, retry.Outcome);
        Assert.Equal("admin_user_provisioning_request_conflict", retry.Code);
        Assert.Equal(1, handler.CreateCount);
        Assert.Empty(await db.Users.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task ActiveRequestReplayIsIdempotentAndDoesNotReactivateExternallyDisabledAccount()
    {
        await using var db = Db();
        var organization = await CreateOrganizationAsync(db);
        var handler = new FakeKeycloakHandler();
        var service = CreateService(db, handler);
        var request = Request(organization);
        var actor = Guid.NewGuid().ToString("D");

        var first = await service.ProvisionAsync(request, actor, "trace-first", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Active, first.Outcome);
        var firstUpdatedAt = await db.AdminUserProvisioningRequests.AsNoTracking()
            .Select(x => x.UpdatedAtUtc).SingleAsync();
        var replay = await service.ProvisionAsync(request, actor, "trace-replay", null, CancellationToken.None);
        Assert.Equal(AdminUserProvisioningOutcome.Active, replay.Outcome);
        var replayUpdatedAt = await db.AdminUserProvisioningRequests.AsNoTracking()
            .Select(x => x.UpdatedAtUtc).SingleAsync();
        Assert.Equal(firstUpdatedAt, replayUpdatedAt);
        Assert.Equal(first.UserId, replay.UserId);
        Assert.Equal(1, handler.CreateCount);
        Assert.Equal(1, handler.EnableCount);
        Assert.Equal(3, await db.AuditEvents.AsNoTracking().CountAsync());

        handler.Account!.Enabled = false;
        var disabledReplay = await service.ProvisionAsync(
            request, actor, "trace-disabled-replay", null, CancellationToken.None);

        Assert.Equal(AdminUserProvisioningOutcome.Conflict, disabledReplay.Outcome);
        Assert.Equal("provisioning_account_activation_state_changed", disabledReplay.Code);
        Assert.False(handler.Account.Enabled);
        Assert.Equal(1, handler.EnableCount);
        Assert.Equal(1, await db.Users.AsNoTracking().CountAsync());
        Assert.Equal(1, await db.Memberships.AsNoTracking().CountAsync());
        Assert.Equal(3, await db.AuditEvents.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task ConcurrentDuplicateRequestsConvergeToOneActiveMembership()
    {
        await using var seedDb = Db();
        var organization = await CreateOrganizationAsync(seedDb);
        await using var firstDb = Db();
        await using var secondDb = Db();
        var handler = new FakeKeycloakHandler();
        var request = Request(organization);
        var actor = Guid.NewGuid().ToString("D");

        var firstTask = CreateService(firstDb, handler).ProvisionAsync(
            request, actor, "trace-concurrent-first", null, CancellationToken.None);
        var secondTask = CreateService(secondDb, handler).ProvisionAsync(
            request, actor, "trace-concurrent-second", null, CancellationToken.None);
        var results = await Task.WhenAll(firstTask, secondTask);

        Assert.All(results, result => Assert.Equal(AdminUserProvisioningOutcome.Active, result.Outcome));
        Assert.Equal(results[0].UserId, results[1].UserId);
        Assert.Single(await seedDb.Users.AsNoTracking().ToListAsync());
        Assert.Single(await seedDb.Memberships.AsNoTracking().ToListAsync());
        Assert.Equal("ACTIVE", (await seedDb.AdminUserProvisioningRequests.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(3, await seedDb.AuditEvents.AsNoTracking().CountAsync());
        Assert.NotNull(handler.Account);
        Assert.True(handler.Account!.Enabled);
        Assert.InRange(handler.CreateCount, 1, 2);
        Assert.InRange(handler.EnableCount, 1, 2);
    }

    [Fact]
    public async Task AccountCreatedByAnotherRequestIsNeverAdopted()
    {
        await using var db = Db();
        var organization = await CreateOrganizationAsync(db);
        var handler = new FakeKeycloakHandler();
        handler.Seed(
            "09120000001", "Ali", "Rezaei", "ali@example.org",
            Guid.NewGuid(), new string('A', 64));
        var service = CreateService(db, handler);
        var request = Request(organization);

        var result = await service.ProvisionAsync(
            request, Guid.NewGuid().ToString("D"), "trace-other-account", null, CancellationToken.None);

        Assert.Equal(AdminUserProvisioningOutcome.Conflict, result.Outcome);
        Assert.Equal("account_exists_or_pending", result.Code);
        Assert.Equal(1, handler.CreateCount);
        Assert.Empty(await db.Users.AsNoTracking().ToListAsync());
        Assert.Empty(await db.Memberships.AsNoTracking().ToListAsync());
        Assert.Equal("PENDING", (await db.AdminUserProvisioningRequests.AsNoTracking().SingleAsync()).Status);
    }

    private static async Task<Guid> CreateOrganizationAsync(MoonDbContext db)
    {
        var organization = new Organization
        {
            Name = "Provisioning Test House",
            Type = "creative_house",
            Status = "active"
        };
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();
        Assert.True(await db.Roles.AnyAsync(x => x.Id == SystemRoles.ProductOwnerId && x.Code == SystemRoles.ProductOwner));
        return organization.Id;
    }

    private static ProvisionAdminUser Request(Guid organizationId) => new(
        Guid.NewGuid(), organizationId, SystemRoles.ProductOwner,
        "09120000001", "Ali Rezaei", "ali@example.org", true);

    private static AdminUserProvisioningService CreateService(MoonDbContext db, FakeKeycloakHandler handler)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["KeycloakProvisioning:Authority"] = "https://keycloak.test/realms/moon",
            ["KeycloakProvisioning:ClientSecret"] = "test-secret"
        }).Build();
        return new AdminUserProvisioningService(db, new KeycloakAccountClient(new HttpClient(handler), configuration));
    }

    private sealed class FakeKeycloakHandler : HttpMessageHandler
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        public FakeAccount? Account { get; private set; }
        public int CreateCount { get; private set; }
        public int EnableCount { get; private set; }
        public bool LoseCreateAcknowledgementOnce { get; set; }
        public bool FailNextUserLookupOnce { get; set; }
        public bool LoseEnableAcknowledgementOnce { get; set; }

        public void Seed(string username, string firstName, string lastName, string email, Guid requestId, string digest)
        {
            Account = new FakeAccount(Guid.NewGuid(), username, firstName, lastName, email, false, requestId, digest);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, new { access_token = "test-access-token" });

            if (uri.AbsolutePath == "/admin/realms/moon/users" && request.Method == HttpMethod.Post)
            {
                CreateCount++;
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var root = body.RootElement;
                var username = root.GetProperty("username").GetString()!;
                if (Account is not null && Account.Username == username)
                    return new HttpResponseMessage(HttpStatusCode.Conflict);
                var attributes = root.GetProperty("attributes");
                Account = new FakeAccount(
                    Guid.NewGuid(), username,
                    root.GetProperty("firstName").GetString()!,
                    root.GetProperty("lastName").GetString()!,
                    root.GetProperty("email").GetString()!,
                    root.GetProperty("enabled").GetBoolean(),
                    Guid.Parse(attributes.GetProperty("moonAdminUserProvisioningRequestId")[0].GetString()!),
                    attributes.GetProperty("moonAdminUserProvisioningPayloadDigest")[0].GetString()!);
                if (LoseCreateAcknowledgementOnce)
                {
                    LoseCreateAcknowledgementOnce = false;
                    throw new HttpRequestException("simulated create acknowledgement loss");
                }
                var created = new HttpResponseMessage(HttpStatusCode.Created);
                created.Headers.Location = new Uri(uri.ToString() + "/" + Account.Id.ToString("D"));
                return created;
            }

            if (uri.AbsolutePath == "/admin/realms/moon/users" && request.Method == HttpMethod.Get)
            {
                if (FailNextUserLookupOnce)
                {
                    FailNextUserLookupOnce = false;
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }
                var username = Uri.UnescapeDataString(uri.Query.Split("username=", StringSplitOptions.None)[1].Split('&')[0]);
                object[] rows = Account is not null && Account.Username == username
                    ? [Account.ToJson()]
                    : [];
                return Json(HttpStatusCode.OK, rows);
            }

            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 5 && segments[0] == "admin" && segments[1] == "realms"
                && segments[2] == "moon" && segments[3] == "users"
                && Guid.TryParse(segments[4], out var userId))
            {
                if (Account is null || Account.Id != userId)
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (request.Method == HttpMethod.Get)
                    return Json(HttpStatusCode.OK, Account.ToJson());
                if (request.Method == HttpMethod.Put)
                {
                    EnableCount++;
                    using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                    Account.Enabled = body.RootElement.GetProperty("enabled").GetBoolean();
                    if (LoseEnableAcknowledgementOnce)
                    {
                        LoseEnableAcknowledgementOnce = false;
                        throw new HttpRequestException("simulated enable acknowledgement loss");
                    }
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            finally
            {
                gate.Release();
            }
        }

        private static HttpResponseMessage Json<T>(HttpStatusCode status, T value) =>
            new(status) { Content = JsonContent.Create(value) };
    }

    private sealed class FakeAccount(
        Guid id, string username, string firstName, string lastName, string email,
        bool enabled, Guid requestId, string payloadDigest)
    {
        public Guid Id { get; } = id;
        public string Username { get; } = username;
        public bool Enabled { get; set; } = enabled;

        public object ToJson() => new
        {
            id = Id.ToString("D"),
            username = Username,
            firstName,
            lastName,
            email,
            enabled = Enabled,
            requiredActions = Array.Empty<string>(),
            attributes = new Dictionary<string, string[]>
            {
                ["moonAdminUserProvisioningRequestId"] = [requestId.ToString("D")],
                ["moonAdminUserProvisioningPayloadDigest"] = [payloadDigest]
            }
        };
    }
}
