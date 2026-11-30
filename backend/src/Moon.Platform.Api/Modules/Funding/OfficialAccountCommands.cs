using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OfficialAccountCommand(Guid OrganizationId, Guid AccountRef, string Kind,
    int ExpectedRevision, Guid CommandId);
public sealed record OfficialAccountCommandProof(string ActorSubject, string EvidenceRef);
public sealed record OfficialAccountCommandResult(string Code, RecordedOfficialAccount? Account = null);

// Trusted server-side adapter must acquire the principal/capability lock
// inside this transaction, resolve the protected account reference and validate
// authoritative ownership/validity evidence for verification.
// HTTP mutations require exactly one trusted adapter; no runtime source is registered.
public interface IOfficialAccountAdmission
{
    Task<OfficialAccountCommandProof?> VerifyAsync(ClaimsPrincipal caller, OfficialAccountCommand command,
        MoonDbContext db, CancellationToken ct);
}

public sealed class OfficialAccountCommands(MoonDbContext db, IOfficialAccountAdmission admission)
{
    public async Task<OfficialAccountCommandResult> ExecuteAsync(ClaimsPrincipal caller, OfficialAccountCommand command,
        CancellationToken ct = default)
    {
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject) || subject.Length > 200)
            return new("account_authority_required");
        if (command.OrganizationId == Guid.Empty || command.AccountRef == Guid.Empty || command.CommandId == Guid.Empty
            || command.ExpectedRevision < 0 || command.Kind is not (OfficialAccountHistory.Registered or OfficialAccountHistory.Verified))
            return new("invalid_account_command");
        var role = command.Kind == OfficialAccountHistory.Registered ? SystemRoles.Supervisor : SystemRoles.SystemAdmin;
        if (!caller.HasClaim("roles", role)) return new("account_authority_required");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Organizations.AsNoTracking().AnyAsync(o => o.Id==command.OrganizationId && o.Status=="active"
            && (o.Type=="supervisor" || o.Type=="emdad"),ct))
            return new("registered_organization_required");
        var authority=new ScopedCapabilityService(db);
        var authorized=command.Kind==OfficialAccountHistory.Registered
            ? await authority.AuthorizeAsync(caller,PrincipalDesignationHistory.OrganizationScope(command.OrganizationId),
                command.OrganizationId,"organization.account.register",ct)
            : await authority.AuthorizeAsync(caller,"moon",null,"organization.account.verify",ct);
        if(!authorized.Allowed) return new("account_authority_required");
        var proof = await admission.VerifyAsync(caller, command, db, ct);
        if (proof is null || proof.ActorSubject != subject || string.IsNullOrWhiteSpace(proof.EvidenceRef)
            || proof.EvidenceRef.Length > 200)
            return new("account_evidence_not_verified");
        var key = "moon.official-account:" + command.OrganizationId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.organizations WHERE \"Id\" = {command.OrganizationId} FOR UPDATE", ct);
        if (!await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == command.OrganizationId && o.Status == "active"
            && (o.Type == "supervisor" || o.Type == "emdad"), ct))
            return new("registered_organization_required");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.users WHERE \"ExternalSubject\" = {subject} FOR UPDATE", ct);
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.ExternalSubject == subject && u.IsActive, ct))
            return new("account_authority_required");
        if (command.Kind == OfficialAccountHistory.Registered)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT m.\"Id\" FROM moon.memberships m JOIN moon.users u ON u.\"Id\" = m.\"UserId\" WHERE u.\"ExternalSubject\" = {subject} AND m.\"OrganizationId\" = {command.OrganizationId} FOR UPDATE OF m", ct);
            if (!await (
                from user in db.Users.AsNoTracking()
                join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
                join memberRole in db.Roles.AsNoTracking() on membership.RoleId equals memberRole.Id
                where user.IsActive && user.ExternalSubject == subject && membership.IsActive
                    && membership.OrganizationId == command.OrganizationId
                    && memberRole.Id == SystemRoles.SupervisorId && memberRole.Code == SystemRoles.Supervisor
                select membership.Id).AnyAsync(ct))
                return new("account_authority_required");
        }

        var correlation = command.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.official-account-command:" + correlation}, 0))", ct);
        var rows = await db.OfficialAccountEvents.AsNoTracking().Where(x => x.OrganizationId == command.OrganizationId)
            .OrderBy(x => x.Revision).ToListAsync(ct);
        var current = OfficialAccountHistory.Replay(command.OrganizationId, rows);
        if (await db.OfficialAccountEvents.AsNoTracking().AnyAsync(x => x.CorrelationId == correlation, ct))
            return new("account_command_already_recorded");
        if (current.Revision != command.ExpectedRevision)
            return new("account_revision_changed");
        if (command.Kind == OfficialAccountHistory.Verified && (current.RegistrationEventId is null
            || current.HasRecordedVerification || current.AccountRef != command.AccountRef))
            return new("account_registration_mismatch");
        var e = new OfficialAccountEvent
        {
            OrganizationId = command.OrganizationId, AccountRef = command.AccountRef, Kind = command.Kind,
            Revision = checked(current.Revision + 1), PreviousEventId = current.LastEventId,
            ActorSubject = subject, EvidenceRef = proof.EvidenceRef, CorrelationId = correlation,
            OccurredAtUtc = DateTimeOffset.UtcNow
        };
        db.OfficialAccountEvents.Add(e);
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, "funding.official_account." + command.Kind.ToLowerInvariant(),
            "organization_official_account", command.OrganizationId.ToString(), correlation,
            OrganizationId: command.OrganizationId.ToString(),
            AfterJson: JsonSerializer.Serialize(new { e.Id, e.Revision, e.Kind, e.AccountRef, e.PreviousEventId })), ct);
        rows.Add(e);
        var result = OfficialAccountHistory.Replay(command.OrganizationId, rows);
        await tx.CommitAsync(ct);
        return new("applied", result);
    }
}
