using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ActiveMoonAdminFilterTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);

    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }

    private static ClaimsPrincipal Caller(string subject, bool systemAdmin = true) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim("sub", subject),
            new Claim("roles", systemAdmin ? SystemRoles.SystemAdmin : SystemRoles.Company)
        }, "fixture"));

    private static DefaultHttpContext Http(MoonDbContext db, ClaimsPrincipal caller)
    {
        var http = new DefaultHttpContext { User = caller };
        http.RequestServices = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        return http;
    }

    [Fact]
    public async Task LegacySystemAdminRoleWithoutAcceptedMoonPrincipalIsDenied()
    {
        await using var db = Db();
        var legacy = new AppUser { ExternalSubject = "fixture-legacy-admin" };
        db.Users.Add(legacy);
        await db.SaveChangesAsync();

        var http = Http(db, Caller(legacy.ExternalSubject));
        var nextCalled = false;
        var result = await new ActiveMoonAdminFilter().InvokeAsync(new DefaultEndpointFilterInvocationContext(http), _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>(Results.Ok());
        });

        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(result);
        Assert.False(nextCalled);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task AcceptedPrincipalHoldsPositionLockAcrossEndpointAndRevocationRemovesAccess()
    {
        await using var db = Db();
        var owner = new AppUser { ExternalSubject = "fixture-moon-principal" };
        db.Users.Add(owner);
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, "moon", null, owner);

        var filter = new ActiveMoonAdminFilter();
        var http = Http(db, Caller(owner.ExternalSubject));
        var nextCalled = false;
        var marker = new object();
        var result = await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(http), async _ =>
        {
            nextCalled = true;
            Assert.NotNull(db.Database.CurrentTransaction);
            await using var contender = Db();
            await using var contenderTransaction = await contender.Database.BeginTransactionAsync();
            await using var command = contender.Database.GetDbConnection().CreateCommand();
            command.Transaction = contenderTransaction.GetDbTransaction();
            command.CommandText = "SELECT pg_try_advisory_xact_lock(hashtextextended('moon.principal:moon', 0))";
            var acquired = (bool)(await command.ExecuteScalarAsync())!;
            Assert.False(acquired);
            await contenderTransaction.RollbackAsync();
            return marker;
        });

        Assert.True(nextCalled);
        Assert.Same(marker, result);
        Assert.Null(db.Database.CurrentTransaction);

        var accepted = await db.PrincipalDesignationEvents.AsNoTracking()
            .SingleAsync(x => x.ScopeKey == "moon" && x.Kind == PrincipalDesignationKinds.Accepted);
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey = "moon", Revision = 3, PreviousEventId = accepted.Id,
            Kind = PrincipalDesignationKinds.Revoked, TargetUserId = owner.Id,
            TargetSubject = owner.ExternalSubject, ActorSubject = "fixture-platform-owner",
            EvidenceRef = "fixture-revocation", CorrelationId = Guid.NewGuid().ToString("D"),
            OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var afterRevocation = await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(Http(db, Caller(owner.ExternalSubject))),
            _ => ValueTask.FromResult<object?>(marker));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(afterRevocation);
    }

    [Fact]
    public async Task RequestWaitingForRevocationLockReadsCommittedHistoryAndIsDenied()
    {
        await using var setup = Db();
        var owner = new AppUser { ExternalSubject = "fixture-racing-principal" };
        setup.Users.Add(owner);
        await setup.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(setup, "moon", null, owner);
        var accepted = await setup.PrincipalDesignationEvents.AsNoTracking()
            .SingleAsync(x => x.ScopeKey == "moon" && x.Kind == PrincipalDesignationKinds.Accepted);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        await using var writer = Db();
        await using var revocation = await writer.Database.BeginTransactionAsync(ct);
        await writer.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('moon.principal:moon', 0))", ct);
        writer.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey = "moon", Revision = 3, PreviousEventId = accepted.Id,
            Kind = PrincipalDesignationKinds.Revoked, TargetUserId = owner.Id,
            TargetSubject = owner.ExternalSubject, ActorSubject = "fixture-platform-owner",
            EvidenceRef = "fixture-revocation", CorrelationId = Guid.NewGuid().ToString("D"),
            OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await writer.SaveChangesAsync(ct);

        await using var reader = Db();
        await reader.Database.OpenConnectionAsync(ct);
        int pid;
        await using (var command = reader.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT pg_backend_pid()";
            pid = (int)(await command.ExecuteScalarAsync(ct))!;
        }
        var http = Http(reader, Caller(owner.ExternalSubject));
        http.RequestAborted = ct;
        var invoked = false;
        var pending = new ActiveMoonAdminFilter().InvokeAsync(new DefaultEndpointFilterInvocationContext(http), _ =>
        {
            invoked = true;
            return ValueTask.FromResult<object?>(Results.Ok());
        }).AsTask();
        // Observe the real PostgreSQL lock waiter before committing revocation.
        // A delay alone cannot prove the request encountered the race.
        try
        {
            await using var observer = Db();
            await observer.Database.OpenConnectionAsync(ct);
            await using var command = observer.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM pg_locks WHERE pid = @pid AND locktype = 'advisory' AND NOT granted)";
            var param = command.CreateParameter();
            param.ParameterName = "pid";
            param.Value = pid;
            command.Parameters.Add(param);
            while (!(bool)(await command.ExecuteScalarAsync(ct))!)
            {
                Assert.False(pending.IsCompleted);
                await Task.Delay(20, ct);
            }
            await revocation.CommitAsync(ct);
        }
        catch
        {
            timeout.Cancel();
            try { await pending; } catch (OperationCanceledException) { }
            throw;
        }
        var result = await pending.WaitAsync(ct);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(result);
        Assert.False(invoked);
    }

    [Fact]
    public async Task PendingAppointmentDoesNotGrantLegacyAdminAccess()
    {
        await using var db = Db();
        var pending = new AppUser { ExternalSubject = "fixture-pending-principal" };
        db.Users.Add(pending);
        await db.SaveChangesAsync();
        db.PrincipalDesignationEvents.Add(new PrincipalDesignationEvent
        {
            ScopeKey = "moon", Revision = 1, Kind = PrincipalDesignationKinds.Appointed,
            TargetUserId = pending.Id, TargetSubject = pending.ExternalSubject,
            ActorSubject = "fixture-platform-owner", EvidenceRef = "fixture-owner-appointment",
            CorrelationId = Guid.NewGuid().ToString("D"), OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var result = await new ActiveMoonAdminFilter().InvokeAsync(
            new DefaultEndpointFilterInvocationContext(Http(db, Caller(pending.ExternalSubject))),
            _ => ValueTask.FromResult<object?>(Results.Ok()));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(result);
    }

    [Fact]
    public async Task AcceptedIdentityWithoutRequiredKeycloakRoleIsDenied()
    {
        await using var db = Db();
        var owner = new AppUser { ExternalSubject = "fixture-owner-without-role" };
        db.Users.Add(owner);
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db, "moon", null, owner);

        var result = await new ActiveMoonAdminFilter().InvokeAsync(
            new DefaultEndpointFilterInvocationContext(Http(db, Caller(owner.ExternalSubject, systemAdmin: false))),
            _ => ValueTask.FromResult<object?>(Results.Ok()));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(result);
    }
}
