using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ResidualCapacityHold(Guid InstructionAuditId, Guid SourceProjectId, Guid DestinationProjectId,
    Guid OrganizationId, long AmountRial, string ContributorRef, Guid DestinationVersionId, Guid DestinationAssociationId);

public static class DirectResidualCapacity
{
    public const string Action = "funding.residual.capacity_reserved";
    public const string SubjectType = "residual_capacity";

    // The caller owns the destination project row lock in the active transaction.
    public static async Task<ResidualCapacityHold?> ReadHoldAsync(MoonDbContext db, Guid reservationAuditId,
        CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null || reservationAuditId == Guid.Empty)
            return null;

        var row = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == reservationAuditId
            && x.Action == Action, ct);
        return row is null ? null : ParseHold(row);
    }

    internal static async Task<(bool Valid, Guid? AuditId)> FindByInstructionAsync(MoonDbContext db,
        Guid instructionAuditId, CancellationToken ct)
    {
        var subject = instructionAuditId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(x => x.Action == Action && x.SubjectId == subject)
            .Take(2).ToListAsync(ct);
        if (rows.Count == 0)
            return (true, null);
        if (rows.Count != 1 || ParseHold(rows[0]) is null)
            return (false, null);
        return (true, rows[0].Id);
    }

    internal static Task<Guid> AppendAsync(MoonDbContext db, ResidualCapacityHold hold, string actor, CancellationToken ct)
    {
        var instructionKey = hold.InstructionAuditId.ToString("D");
        return new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, Action, SubjectType, instructionKey,
            instructionKey, OrganizationId: hold.OrganizationId.ToString("D"),
            ProjectId: hold.DestinationProjectId.ToString("D"), AfterJson: JsonSerializer.Serialize(hold)), ct);
    }

    internal static async Task<(decimal Amount, int Count)?> ReadPendingAsync(MoonDbContext db, Guid destinationProjectId,
        Guid destinationVersionId, Guid associationId, Guid organizationId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            return null;
        var projectKey = destinationProjectId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey && x.Action == Action)
            .ToListAsync(ct);
        var amount = 0m;
        var count = 0;
        var instructions = new HashSet<Guid>();
        var receipts = new HashSet<Guid>();
        foreach (var row in rows)
        {
            var hold = ParseHold(row);
            if (hold is null || hold.DestinationVersionId != destinationVersionId || hold.DestinationAssociationId != associationId
                || hold.OrganizationId != organizationId || !instructions.Add(hold.InstructionAuditId))
                return null;
            var holdKey = row.Id.ToString("D");
            var resolutions = await db.AuditEvents.AsNoTracking().Where(x => x.Action == DirectResidualDisposition.TransferAction
                && x.SubjectId == holdKey).Take(2).ToListAsync(ct);
            if (resolutions.Count == 0)
            {
                amount += hold.AmountRial;
                count++;
                continue;
            }

            if (resolutions.Count != 1)
                return null;

            var receiptId = await ReadResolvedReceiptAsync(db, row.Id, hold, resolutions[0], ct);
            if (receiptId is null || !receipts.Add(receiptId.Value))
                return null;
        }
        return (amount, count);
    }

    private static ResidualCapacityHold? ParseHold(AuditEvent row)
    {
        var hold = Deserialize<ResidualCapacityHold>(row.AfterJson);
        if (hold is null || hold.InstructionAuditId == Guid.Empty || hold.DestinationProjectId == Guid.Empty
            || hold.SourceProjectId == Guid.Empty || hold.SourceProjectId == hold.DestinationProjectId
            || hold.OrganizationId == Guid.Empty || hold.DestinationVersionId == Guid.Empty
            || hold.DestinationAssociationId == Guid.Empty || hold.AmountRial <= 0
            || string.IsNullOrWhiteSpace(hold.ContributorRef) || row.SubjectType != SubjectType
            || row.SubjectId != hold.InstructionAuditId.ToString("D") || row.CorrelationId != row.SubjectId
            || row.ProjectId != hold.DestinationProjectId.ToString("D") || row.OrganizationId != hold.OrganizationId.ToString("D"))
            return null;
        return hold;
    }

    private static async Task<Guid?> ReadResolvedReceiptAsync(MoonDbContext db, Guid holdAuditId,
        ResidualCapacityHold hold, AuditEvent row, CancellationToken ct)
    {
        var outcome = Deserialize<RecordedResidualDisposition>(row.AfterJson);
        if (outcome?.Command is not { } command || outcome.Share is not { } share
            || outcome.DestinationReceiptId is not Guid receiptId || row.SubjectType != SubjectType
            || row.OrganizationId != hold.OrganizationId.ToString("D") || row.ProjectId != hold.SourceProjectId.ToString("D")
            || command.ReservationAuditId != holdAuditId
            || (command.SelectionAuditId ?? command.InstructionAuditId) != hold.InstructionAuditId
            || command.SourceProjectId != hold.SourceProjectId || command.DestinationProjectId != hold.DestinationProjectId
            || command.OrganizationId != hold.OrganizationId || share.ContributorRef != hold.ContributorRef
            || share.WholeRial != hold.AmountRial || outcome.AmountRial != hold.AmountRial
            || row.CorrelationId != command.CommandId.ToString("D"))
            return null;
        var receiptKey = receiptId.ToString("D");
        var links = await db.AuditEvents.AsNoTracking().Where(x => x.Action == DirectResidualDisposition.TransferReceiptAction
            && x.SubjectId == receiptKey).Take(2).ToListAsync(ct);
        if (links.Count != 1 || links[0].SubjectType != "residual_transfer_receipt"
            || links[0].OrganizationId != row.OrganizationId || links[0].ProjectId != row.ProjectId
            || links[0].ActorSubject != row.ActorSubject || links[0].CorrelationId != row.CorrelationId)
            return null;
        var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == receiptId, ct);
        return receipt is not null && receipt.ProjectId == hold.DestinationProjectId
            && receipt.ProjectVersionId == hold.DestinationVersionId && receipt.AssociationId == hold.DestinationAssociationId
            && receipt.OrganizationId == hold.OrganizationId && receipt.AmountRial == hold.AmountRial
            && receipt.AccountRef == outcome.AccountRef && receipt.AccountVerificationEventId == outcome.AccountVerificationEventId
            && receipt.ReceivedAtUtc == outcome.OccurredAtUtc
            && hold.ContributorRef == receipt.ContributorKind + ":" + receipt.ContributorRef.ToString("D")
            && receipt.TransactionFingerprint == outcome.TransactionFingerprint ? receiptId : null;
    }

    private static T? Deserialize<T>(string? json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json ?? "null"); }
        catch (JsonException) { return null; }
    }
}
