using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class PrincipalOnlineSessionTerminationTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Termination(bool success):IPrincipalOnlineSessionTerminator
    {
        public List<(string Subject,DateTimeOffset Cutoff)> Calls{get;}=[];
        public Task<bool> TerminatePriorOnlineSessionsAsync(string subject,DateTimeOffset cutoff,CancellationToken ct)
        {Calls.Add((subject,cutoff));return Task.FromResult(success);}
    }
    [Fact]
    public async Task OnlyCommittedRevocationMayTriggerCleanupAndFailureDoesNotRecordCompletion()
    {
        await using var db=Db();
        var user=new AppUser{ExternalSubject=Guid.NewGuid().ToString("D")};
        db.Users.Add(user);await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"moon",null,user);
        var accepted=await db.PrincipalDesignationEvents.SingleAsync(x=>x.Kind==PrincipalDesignationKinds.Accepted);
        var fail=new Termination(false);var ok=new Termination(true);
        var service=new PrincipalOnlineSessionTermination(db,fail);
        Assert.Equal("revocation_not_found",await service.ReconcileAsync(accepted.Id));
        Assert.Empty(fail.Calls);
        var evt=new PrincipalDesignationEvent{ScopeKey="moon",Revision=3,PreviousEventId=accepted.Id,Kind=PrincipalDesignationKinds.Revoked,
            TargetUserId=user.Id,TargetSubject=user.ExternalSubject,ActorSubject="fixture-owner",EvidenceRef="fixture-only",
            CorrelationId=Guid.NewGuid().ToString("D"),OccurredAtUtc=DateTimeOffset.UtcNow.AddSeconds(-1)};
        db.PrincipalDesignationEvents.Add(evt);await db.SaveChangesAsync();
        Assert.Equal("online_sessions_unverified",await service.ReconcileAsync(evt.Id));
        Assert.Equal(user.ExternalSubject,Assert.Single(fail.Calls).Subject);
        Assert.Empty(await db.AuditEvents.Where(a=>a.Action=="identity.principal.online_sessions_verified").ToListAsync());
        var recovery=new PrincipalOnlineSessionTermination(db,ok);
        Assert.Equal("verified_online_sessions",await recovery.ReconcileAsync(evt.Id));
        Assert.Equal("already_verified",await recovery.ReconcileAsync(evt.Id));
        Assert.Single(ok.Calls);
        Assert.Single(await db.AuditEvents.Where(a=>a.Action=="identity.principal.online_sessions_verified").ToListAsync());
    }
}
