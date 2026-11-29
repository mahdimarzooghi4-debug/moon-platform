using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ResidualChoiceCommand(Guid CommandId, Guid ProjectId, Guid OrganizationId,
    Guid StopAuditId, Guid ReconciliationAuditId, string Kind, Guid? DestinationProjectId);

public sealed record VerifiedResidualChoice(ResidualChoiceCommand Command, string ActorSubject,
    string ContributorRef, string NotificationEvidenceRef, DateTimeOffset DecisionDeadlineUtc);

public interface IResidualChoiceAdmission
{
    // Bind the authenticated contributor and the approved decision window to
    // actual notification evidence for this stopped project.
    Task<VerifiedResidualChoice?> VerifyAsync(ClaimsPrincipal caller, ResidualChoiceCommand command,
        CancellationToken cancellationToken);

    // Evaluate current project eligibility, including the funding window,
    // while the command holds both project locks.
    Task<bool> IsDestinationEligibleAsync(Guid projectId, MoonDbContext db, CancellationToken cancellationToken);
}

public sealed record ResidualChoiceResult(string Code, Guid? AuditId = null);

public sealed class DirectResidualChoices(MoonDbContext db, IResidualChoiceAdmission admission, TimeProvider clock)
{
    public const string Action = "funding.residual.choice_recorded";

    public async Task<ResidualChoiceResult> RecordAsync(ClaimsPrincipal caller, ResidualChoiceCommand command,
        CancellationToken ct = default)
    {
        if (command.CommandId == Guid.Empty || command.ProjectId == Guid.Empty || command.OrganizationId == Guid.Empty
            || command.StopAuditId == Guid.Empty || command.ReconciliationAuditId == Guid.Empty
            || command.DestinationProjectId == Guid.Empty
            || command.Kind is not (ResidualInstructionKinds.Return or ResidualInstructionKinds.Transfer
                or ResidualInstructionKinds.DelegateAineh))
            return new("invalid_residual_choice");

        var actor = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || !ValidEvidence(actor))
            return new("contributor_identity_required");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({Action + ":" + command.CommandId.ToString("D")},0))", ct);

        // Lock both projects in stable order for concurrent destination checks.
        var projectIds = new[] { command.ProjectId, command.DestinationProjectId ?? command.ProjectId };
        foreach (var projectId in projectIds.Distinct().Order())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);

        var residual = await DirectStoppedResidual.ReadCurrentAsync(db, command.ProjectId,
            command.OrganizationId, command.StopAuditId, ct);
        if (residual.Code != "already_reconciled" || residual.AuditId != command.ReconciliationAuditId
            || residual.Record is null)
            return new("residual_reconciliation_changed");

        var proof = await admission.VerifyAsync(caller, command, ct);
        if (proof is null || proof.Command != command || proof.ActorSubject != actor
            || !ValidEvidence(proof.NotificationEvidenceRef))
            return new("residual_choice_evidence_unverified");

        var share = residual.Record.Shares.SingleOrDefault(x => x.ContributorRef == proof.ContributorRef);
        if (share is null)
            return new("contributor_share_not_found");

        var projectKey = command.ProjectId.ToString("D");
        var commandKey = command.CommandId.ToString("D");
        var existing = await db.AuditEvents.AsNoTracking().Where(x => x.Action == Action
            && (x.CorrelationId == commandKey || (x.ProjectId == projectKey && x.SubjectId == share.ContributorRef)))
            .Take(2).ToListAsync(ct);
        if (existing.Count != 0)
        {
            if (existing.Count == 1 && existing[0].CorrelationId == commandKey && existing[0].ProjectId == projectKey
                && existing[0].SubjectId == share.ContributorRef && existing[0].ActorSubject == actor
                && existing[0].AfterJson == JsonSerializer.Serialize(new RecordedChoice(command, share,
                    proof.NotificationEvidenceRef, proof.DecisionDeadlineUtc)))
                return new("already_recorded", existing[0].Id);
            return new("instruction_already_recorded");
        }

        Guid? destinationOrganizationId = null;
        long? capacity = null;
        if (command.Kind == ResidualInstructionKinds.Transfer && command.DestinationProjectId is Guid destination
            && destination != command.ProjectId)
        {
            var receiving = await db.ProjectReceivingOrganizations.AsNoTracking()
                .SingleOrDefaultAsync(x => x.ProjectId == destination, ct);
            destinationOrganizationId = receiving?.RegisteredOrganizationId;
            if (destinationOrganizationId == command.OrganizationId)
                capacity = await ReadCapacityAsync(destination, ct);
        }

        var blocker = ResidualInstructionBoundary.Blocker(new(command.ProjectId, command.OrganizationId,
            share.ContributorRef, command.Kind, share.WholeRial, true, true, true, true,
            proof.DecisionDeadlineUtc, clock.GetUtcNow(), false, true, false, false,
            command.DestinationProjectId, destinationOrganizationId, capacity, capacity.HasValue));
        if (blocker is not null)
            return new(blocker);

        // This audit records the contributor’s request. Capacity is rechecked at execution.
        var payload = new RecordedChoice(command, share, proof.NotificationEvidenceRef, proof.DecisionDeadlineUtc);
        var auditId = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor!, Action, "residual_choice",
            share.ContributorRef, commandKey, OrganizationId: command.OrganizationId.ToString("D"), ProjectId: projectKey,
            AfterJson: JsonSerializer.Serialize(payload)), ct);
        await transaction.CommitAsync(ct);
        return new("recorded", auditId);
    }

    private async Task<long?> ReadCapacityAsync(Guid projectId, CancellationToken ct)
    {
        if (!await admission.IsDestinationEligibleAsync(projectId, db, ct))
            return null;

        var projectKey = projectId.ToString("D");
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.ProjectId == projectKey
            && (x.Action == DirectFundingClosure.Action || x.Action == "execution.project.stopped"
                || x.Action == "execution.operational_closed" || x.Action == "execution.start.authorized"), ct))
            return null;

        var snapshot = await DirectFundingClosure.ReadSnapshotAsync(db, projectId, ct);
        if (snapshot is null || snapshot.ReceivedRial > snapshot.TargetRial)
            return null;

        var pending = await db.DirectContributionReservations.AsNoTracking().Where(x => x.ProjectId == projectId
            && !db.DirectReservationResolutions.Any(r => r.ReservationId == x.Id)).SumAsync(x => (decimal)x.AmountRial, ct);
        var remaining = snapshot.TargetRial - snapshot.ReceivedRial;
        return pending >= remaining ? 0 : remaining - (long)pending;
    }

    private static bool ValidEvidence(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200;

    private sealed record RecordedChoice(ResidualChoiceCommand Command, RecordedResidualShare Share,
        string NotificationEvidenceRef, DateTimeOffset DecisionDeadlineUtc);
}
