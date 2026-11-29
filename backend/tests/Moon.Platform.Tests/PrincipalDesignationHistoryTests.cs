using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalDesignationHistoryTests : IAsyncLifetime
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

    private static PrincipalDesignationEvent Event(string scope, Guid? context, AppUser target, string kind,
        int revision, Guid? previous, string actor) => new()
    {
        ScopeKey = scope, OrganizationId = context, TargetUserId = target.Id, TargetSubject = target.ExternalSubject,
        Kind = kind, Revision = revision, PreviousEventId = previous, ActorSubject = actor,
        EvidenceRef = "fixture-evidence", CorrelationId = Guid.NewGuid().ToString(), OccurredAtUtc = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task HistoryIsEmptyInitiallyAndDatabaseGuardsScopeLineageAndTransitions()
    {
        await using var db = Db();
        var user = new AppUser { ExternalSubject = "fixture-first" };
        var replacement = new AppUser { ExternalSubject = "fixture-next" };
        var house = new Organization { Name = "Fixture Aineh", Type = "creative_house" };
        var org = new Organization { Name = "Fixture org", Type = "supervisor" };
        var company = new Organization { Name = "Fixture company", Type = "company" };
        db.Users.AddRange(user, replacement);
        db.Organizations.AddRange(house, org, company);
        db.Memberships.Add(new Membership { UserId = user.Id, OrganizationId = house.Id, RoleId = SystemRoles.ProductOwnerId });
        await db.SaveChangesAsync();
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
        Assert.Equal(PrincipalDesignationHistory.Vacant, PrincipalDesignationHistory.Replay("aineh", house.Id, []).State);

        async Task Insert(PrincipalDesignationEvent e)
        {
            await using var writer = Db();
            writer.PrincipalDesignationEvents.Add(e);
            await writer.SaveChangesAsync();
        }
        async Task Reject(PrincipalDesignationEvent e) =>
            await Assert.ThrowsAsync<DbUpdateException>(() => Insert(e));
        var appointed = Event("aineh",house.Id,user,PrincipalDesignationKinds.Appointed,1,null,"fixture-appointing-actor");
        await Reject(Event("aineh",house.Id,user,PrincipalDesignationKinds.Accepted,1,null,user.ExternalSubject));
        await Reject(Event("aineh",org.Id,user,PrincipalDesignationKinds.Appointed,1,null,"fixture"));
        await Reject(Event(PrincipalDesignationHistory.OrganizationScope(company.Id),company.Id,user,PrincipalDesignationKinds.Appointed,1,null,"fixture"));
        await Insert(appointed);
        Assert.Equal(PrincipalDesignationHistory.Pending, PrincipalDesignationHistory.Replay("aineh",house.Id,[appointed]).State);
        await Reject(Event("aineh",house.Id,replacement,PrincipalDesignationKinds.Appointed,2,appointed.Id,"fixture"));
        await Reject(Event("aineh",house.Id,user,PrincipalDesignationKinds.Accepted,2,appointed.Id,replacement.ExternalSubject));
        await Reject(Event("aineh",house.Id,replacement,PrincipalDesignationKinds.Accepted,2,appointed.Id,replacement.ExternalSubject));
        var accepted = Event("aineh",house.Id,user,PrincipalDesignationKinds.Accepted,2,appointed.Id,user.ExternalSubject);
        await Insert(accepted);
        await Reject(Event("aineh",house.Id,user,PrincipalDesignationKinds.Accepted,3,accepted.Id,user.ExternalSubject));
        var revoked = Event("aineh",house.Id,user,PrincipalDesignationKinds.Revoked,3,accepted.Id,"fixture-appointing-actor");
        await Insert(revoked);
        Assert.Equal(PrincipalDesignationHistory.Vacant, PrincipalDesignationHistory.Replay("aineh",house.Id,[appointed,accepted,revoked]).State);
        await Reject(Event("aineh",house.Id,user,PrincipalDesignationKinds.Accepted,4,revoked.Id,user.ExternalSubject));
        var next = Event("aineh",house.Id,replacement,PrincipalDesignationKinds.Appointed,4,revoked.Id,"fixture-appointing-actor");
        await Insert(next);
        var rows = await db.PrincipalDesignationEvents.AsNoTracking().OrderBy(x => x.Revision).ToListAsync();
        var projection = PrincipalDesignationHistory.Replay("aineh",house.Id,rows);
        Assert.Equal(4,projection.Revision);
        Assert.Equal(next.Id,projection.LastEventId);
        Assert.Equal(PrincipalDesignationHistory.Pending,projection.State);
        Assert.Equal(replacement.Id,projection.RecordedUserId);
        Assert.Throws<InvalidOperationException>(() => PrincipalDesignationHistory.Replay("aineh",house.Id,[appointed,revoked]));
        Assert.Throws<InvalidOperationException>(() => PrincipalDesignationHistory.Replay("aineh",org.Id,rows));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.principal_designation_events SET \"ActorSubject\" = 'tampered' WHERE \"Id\" = {accepted.Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM moon.principal_designation_events WHERE \"Id\" = {next.Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync("TRUNCATE moon.principal_designation_events"));
        Assert.Equal(4,await db.PrincipalDesignationEvents.CountAsync());
        Assert.Single(await db.Memberships.ToListAsync());
    }

    [Fact]
    public async Task ConcurrentInitialAppointmentHasOnlyOneWinnerPerPosition()
    {
        await using var db = Db();
        var a = new AppUser { ExternalSubject = "fixture-a" };
        var b = new AppUser { ExternalSubject = "fixture-b" };
        db.Users.AddRange(a,b);
        await db.SaveChangesAsync();
        async Task<bool> TryInsert(AppUser user)
        {
            await using var writer = Db();
            writer.PrincipalDesignationEvents.Add(Event("moon",null,user,PrincipalDesignationKinds.Appointed,1,null,"fixture-owner"));
            try { await writer.SaveChangesAsync(); return true; }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" or "23514" }) { return false; }
        }
        var results = await Task.WhenAll(TryInsert(a),TryInsert(b));
        Assert.Single(results,x => x);
        var row = await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync();
        Assert.Equal(PrincipalDesignationHistory.Pending,PrincipalDesignationHistory.Replay("moon",null,[row]).State);
    }
}
