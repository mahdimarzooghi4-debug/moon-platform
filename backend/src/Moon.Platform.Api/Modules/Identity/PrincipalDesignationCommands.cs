using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record PrincipalDesignationCommand(string ScopeKey, Guid? OrganizationId, string Operation,
    Guid TargetUserId, int ExpectedRevision, Guid CommandId);

public static class PrincipalDesignationOperations
{
    public const string Appoint = "APPOINT";
    public const string Accept = "ACCEPT";
    public const string Revoke = "REVOKE";
    public const string Replace = "REPLACE";
}

// Trusted server-side integration boundary, NOT an HTTP request DTO or token claim mapper.
// A real adapter must verify the owner decision, signed authentication, canonical mobile
// and acceptance evidence as applicable. For Moon appointment/replacement it must bind
// the owner's specifically designated mobile to the exact target account.
public sealed record VerifiedPrincipalCommandEvidence(string ActorSubject, string EvidenceRef,
    bool OwnerAuthority, bool AuthenticatedMoonActor, bool MobileAcceptance);
public interface IPrincipalCommandEvidenceVerifier
{
    Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,
        PrincipalDesignationCommand command, CancellationToken ct);
}

public sealed record PrincipalCommandResult(string Code, RecordedPrincipalState? RecordedState = null)
{
    public bool Succeeded => Code == "applied";
}

// Internal transaction service. Deliberately not registered/exposed until the verified
// owner/mobile adapter and coordinated account/session revocation path are implemented.
public sealed class PrincipalDesignationCommands(MoonDbContext db, IPrincipalCommandEvidenceVerifier verifier)
{
    public async Task<PrincipalCommandResult> ExecuteAsync(ClaimsPrincipal caller,
        PrincipalDesignationCommand command, CancellationToken ct = default)
    {
        if (command.CommandId == Guid.Empty || command.TargetUserId == Guid.Empty || command.ExpectedRevision < 0
            || !ValidScope(command.ScopeKey, command.OrganizationId)
            || command.Operation is not (PrincipalDesignationOperations.Appoint or PrincipalDesignationOperations.Accept
                or PrincipalDesignationOperations.Revoke or PrincipalDesignationOperations.Replace))
            return new("invalid_command");

        var proof = await verifier.VerifyAsync(caller, command, ct);
        if (proof is null || string.IsNullOrWhiteSpace(proof.ActorSubject) || proof.ActorSubject.Length > 200
            || string.IsNullOrWhiteSpace(proof.EvidenceRef) || proof.EvidenceRef.Length > 200)
            return new("authority_not_verified");
        if (command.Operation == PrincipalDesignationOperations.Accept)
        {
            if (!proof.MobileAcceptance || caller.Identity?.IsAuthenticated != true
                || caller.FindFirstValue("sub") != proof.ActorSubject)
                return new("mobile_acceptance_not_verified");
        }
        else if (command.ScopeKey == "moon" ? !proof.OwnerAuthority :
            !proof.AuthenticatedMoonActor || caller.Identity?.IsAuthenticated != true
                || caller.FindFirstValue("sub") != proof.ActorSubject || !caller.HasClaim("roles", SystemRoles.SystemAdmin))
            return new("authority_not_verified");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Global ordering: Moon position first, then target position. Same lock
        // namespace as the database history guard; revocation cannot race a
        // new appointment by the outgoing Moon principal through this service.
        await LockScope("moon", ct);
        if (command.ScopeKey != "moon")
            await LockScope(command.ScopeKey, ct);
        var current = await ReadState(command.ScopeKey, command.OrganizationId, ct);
        if (command.Operation != PrincipalDesignationOperations.Accept && command.ScopeKey != "moon")
        {
            var moon = await ReadState("moon", null, ct);
            if (moon.State != PrincipalDesignationHistory.Accepted || moon.RecordedSubject != proof.ActorSubject
                || moon.RecordedUserId is not Guid actorId || !await ActiveIdentity(actorId, proof.ActorSubject, ct)
                || !(await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,PrincipalCapabilityBoundary.ManageSubordinateAccess,ct)).Allowed)
                return new("moon_principal_required");
        }
        if (command.Operation == PrincipalDesignationOperations.Accept
            && (current.State != PrincipalDesignationHistory.Pending || current.RecordedUserId != command.TargetUserId
                || current.RecordedSubject != proof.ActorSubject))
            return new("pending_target_required");

        var correlation = command.CommandId.ToString("D");
        // Never replay side effects or return another actor's previous result.
        if (await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(
            e => e.CorrelationId == correlation, ct))
            return new("command_already_recorded");
        if (current.Revision != command.ExpectedRevision)
            return new("principal_revision_changed");
        if (command.OrganizationId is Guid orgId && !await ValidContext(command.ScopeKey, orgId, ct))
            return new("principal_context_invalid");

        var target = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == command.TargetUserId, ct);
        if (target is null) return new("target_not_found");
        if (command.Operation != PrincipalDesignationOperations.Revoke
            && (!await ActiveIdentity(target.Id, target.ExternalSubject, ct)
                || !await EligibleMembership(command.ScopeKey, command.OrganizationId, target.Id, ct)))
            return new("target_not_eligible");

        var events = new List<PrincipalDesignationEvent>();
        void Append(string kind, Guid user, string subject)
        {
            var e = new PrincipalDesignationEvent
            {
                ScopeKey = command.ScopeKey, OrganizationId = command.OrganizationId,
                Revision = checked(current.Revision + 1), PreviousEventId = current.LastEventId, Kind = kind,
                TargetUserId = user, TargetSubject = subject, ActorSubject = proof.ActorSubject,
                EvidenceRef = proof.EvidenceRef, CorrelationId = correlation, OccurredAtUtc = DateTimeOffset.UtcNow
            };
            events.Add(e);
            current = kind switch
            {
                PrincipalDesignationKinds.Appointed => new(command.ScopeKey, command.OrganizationId, e.Revision,
                    e.Id, PrincipalDesignationHistory.Pending, user, subject),
                PrincipalDesignationKinds.Accepted => new(command.ScopeKey, command.OrganizationId, e.Revision,
                    e.Id, PrincipalDesignationHistory.Accepted, user, subject),
                _ => new(command.ScopeKey, command.OrganizationId, e.Revision, e.Id, PrincipalDesignationHistory.Vacant, null, null)
            };
        }
        switch (command.Operation)
        {
            case PrincipalDesignationOperations.Appoint when current.State == PrincipalDesignationHistory.Vacant:
                Append(PrincipalDesignationKinds.Appointed, target.Id, target.ExternalSubject);
                break;
            case PrincipalDesignationOperations.Accept:
                Append(PrincipalDesignationKinds.Accepted, target.Id, target.ExternalSubject);
                break;
            case PrincipalDesignationOperations.Revoke when current.RecordedUserId == target.Id
                && current.RecordedSubject == target.ExternalSubject && current.State != PrincipalDesignationHistory.Vacant:
                Append(PrincipalDesignationKinds.Revoked, target.Id, target.ExternalSubject);
                break;
            case PrincipalDesignationOperations.Replace when current.RecordedUserId is Guid previousUser
                && current.RecordedSubject is string previousSubject && previousUser != target.Id
                && current.State != PrincipalDesignationHistory.Vacant:
                Append(PrincipalDesignationKinds.Revoked, previousUser, previousSubject);
                Append(PrincipalDesignationKinds.Appointed, target.Id, target.ExternalSubject);
                break;
            default:
                return new("principal_transition_invalid");
        }

        // Insert in lineage order inside the same transaction; database trigger
        // sees the preceding event even for an atomic replacement.
        foreach (var e in events)
        {
            db.PrincipalDesignationEvents.Add(e);
            await db.SaveChangesAsync(ct);
        }
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(proof.ActorSubject,
            "identity.principal.designation", "principal_position", command.ScopeKey, correlation,
            OrganizationId: command.OrganizationId?.ToString(),
            AfterJson: JsonSerializer.Serialize(new { command.Operation, command.TargetUserId,
                command.ExpectedRevision, current.Revision, current.State, EventIds = events.Select(x => x.Id) })), ct);
        await tx.CommitAsync(ct);
        return new("applied", current);
    }

    private Task LockScope(string scope, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:" + scope}, 0))", ct);

    private async Task<RecordedPrincipalState> ReadState(string scope, Guid? org, CancellationToken ct)
    {
        var rows = await db.PrincipalDesignationEvents.AsNoTracking().Where(x => x.ScopeKey == scope)
            .OrderBy(x => x.Revision).ToListAsync(ct);
        return PrincipalDesignationHistory.Replay(scope, org, rows);
    }

    private async Task<bool> ActiveIdentity(Guid id, string subject, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.users WHERE \"Id\" = {id} FOR UPDATE", ct);
        return await db.Users.AsNoTracking().AnyAsync(x => x.Id == id && x.ExternalSubject == subject && x.IsActive, ct);
    }

    private async Task<bool> ValidContext(string scope, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\" = {id} FOR UPDATE", ct);
        if (scope == "aineh")
            return await db.Organizations.AsNoTracking().CountAsync(x => x.Type == "creative_house", ct) == 1
                && await db.Organizations.AsNoTracking().AnyAsync(x => x.Id == id && x.Type == "creative_house" && x.Status == "active", ct);
        return await db.Organizations.AsNoTracking().AnyAsync(x => x.Id == id && x.Status == "active"
            && (x.Type == "supervisor" || x.Type == "emdad"), ct);
    }

    private async Task<bool> EligibleMembership(string scope, Guid? org, Guid user, CancellationToken ct)
    {
        if (scope == "moon") return true; // explicit owner/verified mobile evidence, never a role-based bootstrap
        var roleId = scope == "aineh" ? SystemRoles.ProductOwnerId : SystemRoles.SupervisorId;
        var roleCode = scope == "aineh" ? SystemRoles.ProductOwner : SystemRoles.Supervisor;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\" = {user} AND \"OrganizationId\" = {org} AND \"RoleId\" = {roleId} FOR UPDATE", ct);
        return await (from member in db.Memberships.AsNoTracking()
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where member.UserId == user && member.OrganizationId == org && member.IsActive
                && role.Id == roleId && role.Code == roleCode select member.Id).AnyAsync(ct);
    }

    private static bool ValidScope(string scope, Guid? org) => org is null ? scope == "moon" :
        org != Guid.Empty && (scope == "aineh" || scope == PrincipalDesignationHistory.OrganizationScope(org.Value));
}
