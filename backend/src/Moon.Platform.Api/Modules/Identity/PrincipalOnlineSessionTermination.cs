using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public interface IPrincipalOnlineSessionTerminator
{
    Task<bool> TerminatePriorOnlineSessionsAsync(string subject,DateTimeOffset revokedAt,CancellationToken ct);
}

// Internal recovery slice. A previously committed immutable revocation is the
// only source of target identity and cutoff. Not an HTTP API or a worker.
public sealed class PrincipalOnlineSessionTermination(MoonDbContext db,IPrincipalOnlineSessionTerminator terminator)
{
    public async Task<string> ReconcileAsync(Guid revocationId,CancellationToken ct=default)
    {
        if(revocationId==Guid.Empty||db.Database.CurrentTransaction is not null)return "invalid_recovery_context";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal-session-cleanup:"+revocationId.ToString("D")},0))",ct);
        var evt=await db.PrincipalDesignationEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==revocationId&&x.Kind==PrincipalDesignationKinds.Revoked,ct);
        if(evt is null||!await db.Users.AsNoTracking().AnyAsync(x=>x.Id==evt.TargetUserId&&x.ExternalSubject==evt.TargetSubject,ct))return "revocation_not_found";
        var refId=evt.Id.ToString("D");
        const string action="identity.principal.online_sessions_verified";
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.Action==action&&x.SubjectType=="principal_revocation"&&x.SubjectId==refId,ct))
            return "already_verified";
        // Remote calls follow the committed revocation and can fail partially.
        // No completion receipt until a subsequent inventory confirms absence.
        if(!await terminator.TerminatePriorOnlineSessionsAsync(evt.TargetSubject,evt.OccurredAtUtc,ct))
            return "online_sessions_unverified";
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest("system:principal-session-cleanup",action,
            "principal_revocation",refId,evt.CorrelationId,OrganizationId:evt.OrganizationId?.ToString()),ct);
        await tx.CommitAsync(ct);
        return "verified_online_sessions";
    }
}
