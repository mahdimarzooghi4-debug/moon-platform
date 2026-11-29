using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed class DirectCorrectedSettlement(MoonDbContext db,IDirectSettlementAdmission admission)
{
    public const string ReportAction="finance.corrected_settlement.reported";
    public const string VerifiedAction="finance.corrected_settlement.verified";
    public async Task<DirectSettlementResult> RecordAsync(ClaimsPrincipal caller,RecordSettlementReportCommand cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Identity)||cmd.ReportId==Guid.Empty||cmd.CommandId==Guid.Empty
            ||!ApprovedReportingBoundary.ValidDigest(cmd.ReportDigest))return new("invalid_settlement_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(cmd.Identity.OrganizationId),cmd.Identity.OrganizationId,
            "finance.settlement.record",ct);
        if(!auth.Allowed)return new("organization_settlement_authority_required");
        await LockProject(cmd.Identity.ProjectId,ct);
        var snapshot=await SnapshotAsync(db,cmd.Identity,ct);
        if(snapshot is null)return new("settlement_history_unresolved");
        var existing = await Reports(db, cmd.Identity.ProjectId, ct);
        if (existing.Any(row => ParseReport(row, cmd.Identity) is null))
            return new("settlement_history_invalid");
        if (existing.Any(row => ParseReport(row, cmd.Identity)?.Snapshot == snapshot))
            return new("settlement_report_already_recorded");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,snapshot,cmd.ReportId,cmd.ReportDigest,db,ct);
        if(!Matches(proof,caller,snapshot,cmd.ReportId,cmd.ReportDigest))return new("settlement_evidence_unverified");
        // Organization approval is not Moon verification. Enforce actual
        // obligations here; the independent verification is a separate command.
        var blocker=FinancialSettlementBoundary.Blocker(proof!.Facts with{MoonVerifiedReport=true});
        if(blocker is not null)return new(blocker);
        var report=new DirectSettlementReport(snapshot,cmd.ReportId,cmd.ReportDigest,proof.EvidenceRef);
        var id=await Append(caller,ReportAction,cmd.Identity,cmd.CommandId,report,ct);
        await tx.CommitAsync(ct);
        return new("reported",id);
    }

    public async Task<DirectSettlementResult> VerifyAsync(ClaimsPrincipal caller,VerifySettlementReportCommand cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Identity)||cmd.ReportAuditId==Guid.Empty||cmd.CommandId==Guid.Empty)return new("invalid_settlement_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,"finance.settlement.verify",ct);
        if(!auth.Allowed)return new("moon_settlement_authority_required");
        await LockProject(cmd.Identity.ProjectId,ct);
        var snapshot=await SnapshotAsync(db,cmd.Identity,ct);
        if(snapshot is null)return new("settlement_history_unresolved");
        var rows = await Reports(db, cmd.Identity.ProjectId, ct);
        var row = rows.SingleOrDefault(x => x.Id == cmd.ReportAuditId);
        if (row is null) return new("settlement_report_changed");
        var report=ParseReport(row,cmd.Identity);
        if(report is null||report.Snapshot!=snapshot)return new("settlement_report_stale");
        if(row.ActorSubject==caller.FindFirstValue("sub"))return new("independent_settlement_reviewer_required");
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.ProjectId == cmd.Identity.ProjectId.ToString()
            && x.Action == VerifiedAction && x.SubjectId == cmd.ReportAuditId.ToString("D"), ct))
            return new("settlement_already_verified");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,snapshot,report.ReportId,report.ReportDigest,db,ct);
        if(!Matches(proof,caller,snapshot,report.ReportId,report.ReportDigest))return new("settlement_evidence_unverified");
        var blocker=FinancialSettlementBoundary.Blocker(proof!.Facts);
        if(blocker is not null)return new(blocker);
        var value=new DirectSettlementVerification(cmd.ReportAuditId,snapshot,report.ReportId,report.ReportDigest,proof.EvidenceRef);
        var id = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, VerifiedAction,
            "corrected_settlement_report", cmd.ReportAuditId.ToString("D"), cmd.CommandId.ToString("D"),
            OrganizationId: cmd.Identity.OrganizationId.ToString("D"), ProjectId: cmd.Identity.ProjectId.ToString("D"),
            AfterJson: JsonSerializer.Serialize(value)), ct);
        await tx.CommitAsync(ct);
        return new("verified",id);
    }

    public static async Task<DirectSettlementResult> ReadCurrentAsync(MoonDbContext db,ExecutionPaymentIdentity identity,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null)return new("transaction_required");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={identity.ProjectId} FOR UPDATE", ct);
        var reports = await Reports(db, identity.ProjectId, ct);
        if (reports.Count == 0)
            return new("settlement_not_recorded");
        var snapshot = await SnapshotAsync(db, identity, ct);
        if (snapshot is null)
            return new("settlement_history_stale");
        var candidates = reports.Select(row => (Row: row, Report: ParseReport(row, identity))).ToArray();
        if (candidates.Any(x => x.Report is null))
            return new("settlement_history_invalid");
        var matches = candidates.Where(x => x.Report!.Snapshot == snapshot).ToArray();
        if (matches.Length != 1)
            return new(matches.Length == 0 ? "settlement_history_stale" : "settlement_history_invalid");

        var (current, candidate) = matches[0];
        var report = candidate!;
        var key = identity.ProjectId.ToString("D");
        var reportKey = current.Id.ToString("D");
        var reviews = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key && x.Action == VerifiedAction
            && x.SubjectId == reportKey).Take(2).ToListAsync(ct);
        if (reviews.Count == 0)
            return new("reported", current.Id);
        if (reviews.Count != 1)
            return new("settlement_history_invalid");
        try
        {
            var row = reviews[0];
            var review = JsonSerializer.Deserialize<DirectSettlementVerification>(row.AfterJson ?? "null");
            if (review is null || review.ReportAuditId != current.Id || review.Snapshot != snapshot
                || review.ReportId != report.ReportId || review.ReportDigest != report.ReportDigest
                || !Evidence(review.EvidenceRef) || !Evidence(row.ActorSubject) || row.ActorSubject == current.ActorSubject
                || row.SubjectType != "corrected_settlement_report" || row.OrganizationId != identity.OrganizationId.ToString("D")
                || row.OccurredAtUtc < current.OccurredAtUtc)
                return new("settlement_history_invalid");
            return new("verified", row.Id);
        }
        catch (JsonException)
        {
            return new("settlement_history_invalid");
        }
    }

    internal static async Task<bool> CanRecordAsync(MoonDbContext db, ExecutionPaymentIdentity identity, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) return false;
        var snapshot = await SnapshotAsync(db, identity, ct);
        if (snapshot is null) return false;
        var reports = await Reports(db, identity.ProjectId, ct);
        return reports.All(row => ParseReport(row, identity) is { } report && report.Snapshot != snapshot);
    }

    // A corrected settlement replaces an independently verified ordinary settlement.
    // The existing settlement contract requires fully reconciled obligations and no residual.
    private static async Task<DirectSettlementSnapshot?> SnapshotAsync(MoonDbContext db, ExecutionPaymentIdentity identity, CancellationToken ct)
    {
        var key = identity.ProjectId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key
            && x.Action != ReportAction && x.Action != VerifiedAction).OrderBy(x => x.Id).ToListAsync(ct);
        if (rows.Any(x => x.Action == "execution.project.stopped" || x.Action.StartsWith("funding.residual.")))
            return null;

        var originalReports = rows.Where(x => x.Action == DirectFinancialSettlement.ReportAction).ToArray();
        var originalReviews = rows.Where(x => x.Action == DirectFinancialSettlement.VerifiedAction).ToArray();
        if (originalReports.Length != 1 || originalReviews.Length != 1)
            return null;
        var original = ParseReport(originalReports[0], identity);
        if (original is null)
            return null;

        DirectSettlementVerification? originalReview;
        try
        {
            originalReview = JsonSerializer.Deserialize<DirectSettlementVerification>(originalReviews[0].AfterJson ?? "null");
        }
        catch (JsonException)
        {
            return null;
        }

        var review = originalReviews[0];
        if (originalReview is null || originalReview.ReportAuditId != originalReports[0].Id
            || originalReview.Snapshot != original.Snapshot || originalReview.ReportId != original.ReportId
            || originalReview.ReportDigest != original.ReportDigest || !Evidence(originalReview.EvidenceRef)
            || !Evidence(review.ActorSubject) || review.ActorSubject == originalReports[0].ActorSubject
            || review.OrganizationId != identity.OrganizationId.ToString("D") || review.SubjectType != "project"
            || review.SubjectId != key || review.OccurredAtUtc < originalReports[0].OccurredAtUtc)
            return null;

        var ends = rows.Where(x => x.Action == "execution.operational_closed").ToArray();
        if (ends.Length != 1 || ends[0].Id != original.Snapshot.OperationalClosureAuditId
            || !rows.Any(x => x.Id == identity.StartAuditId && x.Action == "execution.start.authorized"))
            return null;

        try
        {
            if (rows.Where(x => x.Action == DirectExecutionPayments.PaymentAction).Any(row =>
                JsonSerializer.Deserialize<RecordedExecutionPayment>(row.AfterJson ?? "null")?.Identity != identity))
                return null;
        }
        catch (JsonException)
        {
            return null;
        }

        var amounts = (await DirectFinancialCorrectionProjection.ReadLockedAsync(db, identity.ProjectId, identity.OrganizationId, ct)).Amounts;
        if (amounts is null || amounts.Corrections.Count == 0 || amounts.CorrectedReceiptsRial <= 0
            || amounts.CorrectedReceiptLessPayoutRial != 0 || amounts.CorrectedReceiptsRial > long.MaxValue)
            return null;

        var receipts = await db.DirectFundingReceipts.AsNoTracking().Where(x => x.ProjectId == identity.ProjectId)
            .OrderBy(x => x.Id).ToListAsync(ct);
        var reservations = await db.DirectContributionReservations.AsNoTracking().Where(x => x.ProjectId == identity.ProjectId)
            .OrderBy(x => x.Id).ToListAsync(ct);
        var resolutions = await (from resolution in db.DirectReservationResolutions.AsNoTracking()
            join reservation in db.DirectContributionReservations.AsNoTracking() on resolution.ReservationId equals reservation.Id
            where reservation.ProjectId == identity.ProjectId orderby resolution.ReservationId select resolution).ToListAsync(ct);
        if (reservations.Count != resolutions.Count || receipts.Any(x => x.AssociationId != identity.AssociationId))
            return null;

        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            identity, PriorVerification = review.Id, amounts, receipts, reservations, resolutions,
            History = rows.Select(x => new { x.Id, x.Action, x.ActorSubject, x.SubjectId, x.SubjectType, x.OrganizationId,
                x.CorrelationId, x.OccurredAtUtc, x.BeforeJson, x.AfterJson })
        })));
        return new(identity, ends[0].Id, (long)amounts.CorrectedReceiptsRial, (long)amounts.CorrectedPayoutsRial, digest);
    }

    private static DirectSettlementReport? ParseReport(AuditEvent row,ExecutionPaymentIdentity id)
    {
        try
        {
            var r=JsonSerializer.Deserialize<DirectSettlementReport>(row.AfterJson??"null");
            return r is not null&&r.Snapshot.Identity==id&&r.ReportId!=Guid.Empty&&ApprovedReportingBoundary.ValidDigest(r.ReportDigest)
                &&Evidence(r.EvidenceRef)&&Evidence(row.ActorSubject)&&row.OrganizationId==id.OrganizationId.ToString()
                &&row.SubjectType=="project"&&row.SubjectId==id.ProjectId.ToString()?r:null;
        }
        catch(JsonException){return null;}
    }
    private static bool Matches(VerifiedSettlementEvidence? proof,ClaimsPrincipal caller,DirectSettlementSnapshot s,Guid reportId,string digest)=>
        proof is not null&&proof.Identity==s.Identity&&proof.ReportId==reportId&&proof.ReportDigest==digest
            &&proof.HistoryDigest==s.HistoryDigest&&proof.ActorSubject==caller.FindFirstValue("sub")&&Evidence(proof.EvidenceRef);
    private static Task<List<AuditEvent>> Reports(MoonDbContext db, Guid id, CancellationToken ct) =>
        db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == id.ToString("D") && x.Action == ReportAction).ToListAsync(ct);
    private Task<bool> CommandExists(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.CorrelationId==id.ToString("D"),ct);
    private Task<int> LockProject(Guid id,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id} FOR UPDATE",ct);
    private Task<Guid> Append<T>(ClaimsPrincipal caller,string action,ExecutionPaymentIdentity id,Guid cmd,T value,CancellationToken ct)=>
        new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!,action,"project",id.ProjectId.ToString(),cmd.ToString("D"),
            OrganizationId:id.OrganizationId.ToString(),ProjectId:id.ProjectId.ToString(),AfterJson:JsonSerializer.Serialize(value)),ct);
    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private static bool Valid(ExecutionPaymentIdentity id)=>id.ProjectId!=Guid.Empty&&id.VersionId!=Guid.Empty&&id.AssociationId!=Guid.Empty
        &&id.OrganizationId!=Guid.Empty&&id.StartAuditId!=Guid.Empty&&ApprovedReportingBoundary.ValidDigest(id.PlanDigest);
}
