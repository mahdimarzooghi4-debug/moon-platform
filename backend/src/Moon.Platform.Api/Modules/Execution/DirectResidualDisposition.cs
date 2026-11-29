using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record RecordResidualDispositionCommand(Guid CommandId, Guid SourceProjectId, Guid OrganizationId,
    Guid StopAuditId, Guid ReconciliationAuditId, Guid InstructionAuditId, Guid? SelectionAuditId,
    Guid? ReservationAuditId, Guid? DestinationProjectId, Guid EvidenceId);

public sealed record VerifiedResidualDisposition(RecordResidualDispositionCommand Command, string ActorSubject,
    string ContributorRef, long AmountRial, Guid AccountRef, Guid AccountVerificationEventId,
    DateTimeOffset OccurredAtUtc, string TransactionFingerprint, Guid? DestinationReceiptId,
    string EvidenceRef, string ReconciliationEvidenceRef);

public interface IResidualDispositionAdmission
{
    // The adapter verifies completed execution independently. For a return, it verifies that the
    // beneficiary is the contributor, and for a transfer that the credited receipt is attributable
    // to this source share. No payment instruction or caller assertion suffices.
    Task<VerifiedResidualDisposition?> VerifyAsync(ClaimsPrincipal caller, RecordResidualDispositionCommand command,
        MoonDbContext db, CancellationToken ct);
}

public sealed record RecordedResidualDisposition(RecordResidualDispositionCommand Command, RecordedResidualShare Share,
    long AmountRial, Guid AccountRef, Guid AccountVerificationEventId, DateTimeOffset OccurredAtUtc,
    string TransactionFingerprint, Guid? DestinationReceiptId, string EvidenceRef, string ReconciliationEvidenceRef);

public sealed record ResidualDispositionResult(string Code, Guid? AuditId = null);

public sealed class DirectResidualDisposition(MoonDbContext db, IResidualDispositionAdmission admission, TimeProvider clock)
{
    public const string ReturnAction = "funding.residual.return_recorded";
    public const string TransferAction = "funding.residual.transfer_recorded";
    public const string TransferReceiptAction = "funding.residual.transfer_receipt_linked";

    public async Task<ResidualDispositionResult> RecordAsync(ClaimsPrincipal caller, RecordResidualDispositionCommand command,
        CancellationToken ct = default)
    {
        if (command.CommandId == Guid.Empty || command.SourceProjectId == Guid.Empty || command.OrganizationId == Guid.Empty
            || command.StopAuditId == Guid.Empty || command.ReconciliationAuditId == Guid.Empty
            || command.InstructionAuditId == Guid.Empty || command.SelectionAuditId == Guid.Empty
            || command.ReservationAuditId == Guid.Empty || command.DestinationProjectId == Guid.Empty
            || command.EvidenceId == Guid.Empty || command.DestinationProjectId == command.SourceProjectId
            || command.DestinationProjectId.HasValue != command.ReservationAuditId.HasValue
            || (command.SelectionAuditId.HasValue && !command.DestinationProjectId.HasValue))
            return new("invalid_residual_disposition");

        var isTransfer = command.DestinationProjectId.HasValue;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var authority = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(command.OrganizationId), command.OrganizationId, "finance.payout.record", ct);
        if (!authority.Allowed)
            return new("payout_authority_required");

        var actor = caller.FindFirstValue("sub")!;
        var commandKey = command.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.residual-disposition:" + commandKey},0))", ct);
        foreach (var projectId in new[] { command.SourceProjectId, command.DestinationProjectId ?? command.SourceProjectId }.Distinct().Order())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);

        var projectKey = command.SourceProjectId.ToString("D");
        var organizationKey = command.OrganizationId.ToString("D");
        var history = await db.AuditEvents.AsNoTracking()
            .Where(x => (x.Action == ReturnAction || x.Action == TransferAction)
                && (x.CorrelationId == commandKey || x.ProjectId == projectKey))
            .ToListAsync(ct);
        foreach (var outcome in history)
        {
            var recorded = Read<RecordedResidualDisposition>(outcome.AfterJson);
            if (recorded?.Command is null)
                return new("residual_disposition_history_invalid");

            if (outcome.CorrelationId == commandKey && recorded.Command == command && outcome.ActorSubject == actor)
                return new("already_recorded", outcome.Id);
            if (outcome.CorrelationId == commandKey || recorded.Command.InstructionAuditId == command.InstructionAuditId)
                return new("residual_disposition_already_recorded");
        }

        var residual = await DirectStoppedResidual.ReadCurrentAsync(db, command.SourceProjectId, command.OrganizationId, command.StopAuditId, ct);
        if (residual.Code != "already_reconciled" || residual.AuditId != command.ReconciliationAuditId || residual.Record is null)
            return new("residual_reconciliation_changed");

        var instruction = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == command.InstructionAuditId
            && x.Action == DirectResidualChoices.Action && x.ProjectId == projectKey && x.OrganizationId == organizationKey
            && x.SubjectType == "residual_choice", ct);
        var choice = Read<RecordedChoice>(instruction?.AfterJson);
        if (instruction is null || choice?.Command is not { } initial || choice.Share is not { WholeRial: > 0 } share
            || initial.ProjectId != command.SourceProjectId || initial.OrganizationId != command.OrganizationId
            || initial.StopAuditId != command.StopAuditId || initial.ReconciliationAuditId != command.ReconciliationAuditId
            || instruction.SubjectId != share.ContributorRef || instruction.CorrelationId != initial.CommandId.ToString("D")
            || !residual.Record.Shares.Contains(share))
            return new("residual_instruction_unverified");

        var authorizedAt = instruction.OccurredAtUtc;
        if (command.SelectionAuditId is Guid selectionId)
        {
            var selectionEvent = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == selectionId
                && x.Action == DirectResidualChoices.SelectionAction && x.ProjectId == projectKey && x.OrganizationId == organizationKey
                && x.SubjectId == command.InstructionAuditId.ToString("D") && x.SubjectType == "residual_delegation", ct);
            var selection = Read<RecordedSelection>(selectionEvent?.AfterJson);
            if (initial.Kind != ResidualInstructionKinds.DelegateAineh || initial.DestinationProjectId is not null
                || selectionEvent is null || selection?.Command is not { } selected || selection.Share != share
                || selected.DelegationAuditId != command.InstructionAuditId || selected.ProjectId != command.SourceProjectId
                || selected.OrganizationId != command.OrganizationId || selected.StopAuditId != command.StopAuditId
                || selected.ReconciliationAuditId != command.ReconciliationAuditId || selected.DestinationProjectId != command.DestinationProjectId
                || selectionEvent.CorrelationId != selected.CommandId.ToString("D") || selectionEvent.OccurredAtUtc < authorizedAt)
                return new("residual_instruction_unverified");
            authorizedAt = selectionEvent.OccurredAtUtc;
        }
        else if (initial.Kind != (isTransfer ? ResidualInstructionKinds.Transfer : ResidualInstructionKinds.Return)
            || initial.DestinationProjectId != command.DestinationProjectId)
            return new("residual_instruction_unverified");

        ResidualCapacityHold? hold = null;
        if (command.ReservationAuditId is Guid holdId)
        {
            hold = await DirectResidualCapacity.ReadHoldAsync(db, holdId, ct);
            if (hold is null || hold.InstructionAuditId != (command.SelectionAuditId ?? command.InstructionAuditId)
                || hold.SourceProjectId != command.SourceProjectId || hold.DestinationProjectId != command.DestinationProjectId
                || hold.OrganizationId != command.OrganizationId || hold.ContributorRef != share.ContributorRef
                || hold.AmountRial != share.WholeRial)
                return new("residual_capacity_hold_unverified");

            var holdCreated = await db.AuditEvents.AsNoTracking().Where(x => x.Id == holdId)
                .Select(x => x.OccurredAtUtc).SingleAsync(ct);
            if (holdCreated < authorizedAt)
                return new("residual_capacity_hold_unverified");
            authorizedAt = holdCreated;
        }

        var proof = await admission.VerifyAsync(caller, command, db, ct);
        if (proof is null || proof.Command != command || proof.ActorSubject != actor || proof.ContributorRef != share.ContributorRef
            || proof.AmountRial != share.WholeRial || proof.AccountRef == Guid.Empty || proof.AccountVerificationEventId == Guid.Empty
            || proof.OccurredAtUtc.Offset != TimeSpan.Zero || proof.OccurredAtUtc < authorizedAt || proof.OccurredAtUtc > clock.GetUtcNow()
            || !ApprovedReportingBoundary.ValidDigest(proof.TransactionFingerprint)
            || !Evidence(proof.EvidenceRef) || !Evidence(proof.ReconciliationEvidenceRef)
            || proof.DestinationReceiptId == Guid.Empty || proof.DestinationReceiptId.HasValue != isTransfer)
            return new("residual_disposition_evidence_unverified");

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.official-account:" + organizationKey},0))", ct);
        var accountEvents = await db.OfficialAccountEvents.AsNoTracking().Where(x => x.OrganizationId == command.OrganizationId)
            .OrderBy(x => x.Revision).ToListAsync(ct);
        RecordedOfficialAccount account;
        try
        {
            account = OfficialAccountHistory.Replay(command.OrganizationId, accountEvents.TakeWhile(x => x.OccurredAtUtc <= proof.OccurredAtUtc));
        }
        catch (Exception error) when (error is InvalidOperationException or OverflowException)
        {
            return new("account_history_invalid");
        }
        if (accountEvents.Zip(accountEvents.Skip(1), (before, after) => before.OccurredAtUtc > after.OccurredAtUtc).Any(x => x)
            || account.AccountRef != proof.AccountRef || account.VerificationEventId != proof.AccountVerificationEventId)
            return new("payout_account_unverified");

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-receipt:" + proof.TransactionFingerprint},0))", ct);
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => (x.Action == DirectExecutionPayments.PaymentAction || x.Action == ReturnAction)
            && x.SubjectType == "execution_bank_transaction" && x.SubjectId == proof.TransactionFingerprint, ct))
            return new("bank_transaction_already_recorded");

        if (hold is not null && proof.DestinationReceiptId is Guid receiptId)
        {
            if (await DirectFinancialCorrection.HasUnresolvedProjectionAsync(db, hold.DestinationProjectId, ct))
                return new("residual_destination_receipt_unverified");
            var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == receiptId, ct);
            if (receipt is null || receipt.ProjectId != hold.DestinationProjectId || receipt.OrganizationId != hold.OrganizationId
                || receipt.ProjectVersionId != hold.DestinationVersionId || receipt.AssociationId != hold.DestinationAssociationId
                || receipt.AmountRial != hold.AmountRial || receipt.ReceivedAtUtc != proof.OccurredAtUtc
                || receipt.TransactionFingerprint != proof.TransactionFingerprint
                || receipt.AccountRef != proof.AccountRef || receipt.AccountVerificationEventId != proof.AccountVerificationEventId
                || receipt.ContributorKind + ":" + receipt.ContributorRef.ToString("D") != share.ContributorRef)
                return new("residual_destination_receipt_unverified");

            // A standard incoming-funds reservation cannot also claim this transferred share.
            if (await db.DirectReservationResolutions.AsNoTracking().AnyAsync(x => x.ReceiptId == receiptId, ct))
                return new("residual_destination_receipt_already_allocated");
            var receiptKey = receiptId.ToString("D");
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.Action == TransferReceiptAction
                && x.SubjectType == "residual_transfer_receipt" && x.SubjectId == receiptKey, ct))
                return new("residual_destination_receipt_already_allocated");

            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, TransferReceiptAction, "residual_transfer_receipt",
                receiptKey, commandKey, OrganizationId: organizationKey, ProjectId: projectKey,
                AfterJson: JsonSerializer.Serialize(new { command.InstructionAuditId, command.ReservationAuditId })), ct);
        }
        else if (await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x => x.TransactionFingerprint == proof.TransactionFingerprint, ct))
            return new("bank_transaction_already_recorded");

        var value = new RecordedResidualDisposition(command, share, proof.AmountRial, proof.AccountRef,
            proof.AccountVerificationEventId, proof.OccurredAtUtc, proof.TransactionFingerprint, proof.DestinationReceiptId,
            proof.EvidenceRef, proof.ReconciliationEvidenceRef);
        var id = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, isTransfer ? TransferAction : ReturnAction,
            isTransfer ? "residual_capacity" : "execution_bank_transaction",
            command.ReservationAuditId?.ToString("D") ?? proof.TransactionFingerprint, commandKey,
            OrganizationId: organizationKey, ProjectId: projectKey, AfterJson: JsonSerializer.Serialize(value)), ct);
        await tx.CommitAsync(ct);
        return new("recorded", id);
    }

    private static bool Evidence(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 200;

    private static T? Read<T>(string? json) where T : class
    {
        try { return json is null ? null : JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }

    private sealed record RecordedChoice(ResidualChoiceCommand Command, RecordedResidualShare Share);
    private sealed record RecordedSelection(DelegatedResidualSelectionCommand Command, RecordedResidualShare Share);
}

