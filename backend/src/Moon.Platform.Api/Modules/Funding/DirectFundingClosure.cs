using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record DirectFundingSnapshot(Guid ProjectId,Guid VersionId,Guid AssociationId,Guid OrganizationId,
    string PlanDigest,DateTimeOffset PublishedAtUtc,long TargetRial,long ReceivedRial,int UnresolvedReservations,
    string HistoryDigest,DateTimeOffset? ReservedWindowEndUtc,DateTimeOffset? LatestReceiptUtc,decimal PendingResidualRial=0);
public sealed record VerifiedFundingClosure(Guid ProjectId,string HistoryDigest,DateTimeOffset PublishedAtUtc,
    DateTimeOffset FundingClosesAtUtc,string EvidenceRef,bool CompleteHistory,bool InFlightResolved);
public sealed record DirectFundingClosureRecord(Guid ProjectId,Guid VersionId,Guid AssociationId,Guid OrganizationId,
    string PlanDigest,long TargetRial,long ReceivedRial,string HistoryDigest,DateTimeOffset FundingClosesAtUtc,
    string Outcome,string EvidenceRef);
public sealed record DirectFundingClosureResult(string Code,Guid? AuditId=null,DirectFundingClosureRecord? Closure=null);

// Server-only authoritative financial-history and approved calendar-policy adapter.
// No human decision or client flags can substitute for reconciliation evidence.
public interface IDirectFundingClosureAdmission
{
    Task<VerifiedFundingClosure?> VerifyAsync(DirectFundingSnapshot snapshot,MoonDbContext db,CancellationToken ct);
}

public sealed class DirectFundingClosure(MoonDbContext db,IDirectFundingClosureAdmission admission,TimeProvider? clock=null)
{
    public const string Action="funding.direct.closed";
    public const string Actor="system:moon-funding-closure";
    public const string Full="FULL";
    public const string Shortfall="SHORTFALL_REDESIGN_REQUIRED";
    public const string Zero="ZERO_NO_VIABLE_START";

    public async Task<DirectFundingClosureResult> CloseAsync(Guid projectId,CancellationToken ct=default)
    {
        if(projectId==Guid.Empty)return new("invalid_project");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:moon"},0))",ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE",ct);
        var snapshot=await ReadSnapshotAsync(db,projectId,ct);
        if(snapshot is null)return new("financial_history_unverified");
        var key=projectId.ToString();
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.SubjectType=="project"&&a.SubjectId==key&&
            (a.Action=="execution.project.stopped"||a.Action=="execution.operational_closed"||a.Action=="execution.start.authorized"),ct))
            return new("project_lifecycle_closed");
        var existing=await ReadRecordedAsync(db,snapshot,ct);
        if(existing.Code!="closure_not_recorded")return existing;
        if(snapshot.UnresolvedReservations!=0)return new("pending_payment_unresolved");
        if(snapshot.ReceivedRial>snapshot.TargetRial)return new("observed_excess_requires_refund");
        var proof=await admission.VerifyAsync(snapshot,db,ct);
        if(proof is null||proof.ProjectId!=projectId||proof.HistoryDigest!=snapshot.HistoryDigest
            ||proof.PublishedAtUtc!=snapshot.PublishedAtUtc||!proof.CompleteHistory||!proof.InFlightResolved
            ||string.IsNullOrWhiteSpace(proof.EvidenceRef)||proof.EvidenceRef.Length>200
            ||proof.FundingClosesAtUtc.Offset!=TimeSpan.Zero||proof.FundingClosesAtUtc<=snapshot.PublishedAtUtc
            ||proof.FundingClosesAtUtc!=FundingCalendar.ClosesAtUtc(snapshot.PublishedAtUtc)
            ||(snapshot.ReservedWindowEndUtc is DateTimeOffset cutoff&&cutoff!=proof.FundingClosesAtUtc))
            return new("closure_evidence_unverified");
        // A late actual payment is preserved by receipt recording, but cannot
        // silently be counted as an eligible within-window contribution.
        if(snapshot.LatestReceiptUtc is DateTimeOffset latest&&latest>=proof.FundingClosesAtUtc)
            return new("late_receipt_requires_review");
        if(snapshot.ReceivedRial<snapshot.TargetRial&&(clock??TimeProvider.System).GetUtcNow()<proof.FundingClosesAtUtc)
            return new("funding_window_open");
        var outcome=snapshot.ReceivedRial==snapshot.TargetRial?Full:snapshot.ReceivedRial==0?Zero:Shortfall;
        var record=new DirectFundingClosureRecord(projectId,snapshot.VersionId,snapshot.AssociationId,snapshot.OrganizationId,
            snapshot.PlanDigest,snapshot.TargetRial,snapshot.ReceivedRial,snapshot.HistoryDigest,proof.FundingClosesAtUtc,outcome,proof.EvidenceRef);
        var id=await new AuditWriter(db).AppendAsync(new AuditWriteRequest(Actor,Action,"project",key,Guid.NewGuid().ToString("D"),
            OrganizationId:snapshot.OrganizationId.ToString(),ProjectId:key,AfterJson:JsonSerializer.Serialize(record)),ct);
        await tx.CommitAsync(ct);
        return new("closed",id,record);
    }

    // Call only within the shared project-lock transaction. Recompute against
    // the immutable actual history; a new receipt invalidates the old closure.
    public static async Task<DirectFundingClosureResult> ReadCurrentAsync(MoonDbContext db,Guid projectId,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null)return new("transaction_required");
        var snapshot=await ReadSnapshotAsync(db,projectId,ct);
        return snapshot is null?new("financial_history_unverified"):await ReadRecordedAsync(db,snapshot,ct);
    }

    private static async Task<DirectFundingClosureResult> ReadRecordedAsync(MoonDbContext db,DirectFundingSnapshot snapshot,CancellationToken ct)
    {
        var key=snapshot.ProjectId.ToString();
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="project"&&a.SubjectId==key&&a.Action==Action).Take(2).ToListAsync(ct);
        if(rows.Count==0)return new("closure_not_recorded");
        if(rows.Count!=1)return new("closure_history_ambiguous");
        var row=rows[0];
        DirectFundingClosureRecord? r;
        try{r=JsonSerializer.Deserialize<DirectFundingClosureRecord>(row.AfterJson??"null");}
        catch(JsonException){return new("closure_history_invalid");}
        if(r is null||row.ActorSubject!=Actor||row.ProjectId!=key||row.OrganizationId!=snapshot.OrganizationId.ToString()
            ||r.ProjectId!=snapshot.ProjectId||r.VersionId!=snapshot.VersionId||r.AssociationId!=snapshot.AssociationId
            ||r.OrganizationId!=snapshot.OrganizationId||r.PlanDigest!=snapshot.PlanDigest||r.TargetRial!=snapshot.TargetRial
            ||r.ReceivedRial!=snapshot.ReceivedRial||r.HistoryDigest!=snapshot.HistoryDigest||snapshot.UnresolvedReservations!=0
            ||snapshot.ReceivedRial>snapshot.TargetRial||string.IsNullOrWhiteSpace(r.EvidenceRef)
            ||r.FundingClosesAtUtc.Offset!=TimeSpan.Zero||r.FundingClosesAtUtc<=snapshot.PublishedAtUtc
            ||r.FundingClosesAtUtc-snapshot.PublishedAtUtc>TimeSpan.FromDays(31)
            ||(snapshot.ReservedWindowEndUtc is DateTimeOffset cutoff&&cutoff!=r.FundingClosesAtUtc)
            ||(snapshot.LatestReceiptUtc is DateTimeOffset latest&&latest>=r.FundingClosesAtUtc)
            ||r.Outcome!=(snapshot.ReceivedRial==snapshot.TargetRial?Full:snapshot.ReceivedRial==0?Zero:Shortfall))
            return new("closure_history_stale");
        return new("already_closed",row.Id,r);
    }

    internal static async Task<DirectFundingSnapshot?> ReadSnapshotAsync(MoonDbContext db,Guid projectId,CancellationToken ct)
    {
        if(await DirectFinancialCorrection.HasUnresolvedProjectionAsync(db,projectId,ct))return null;
        var p=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==projectId,ct);
        if(p is null||p.Status!=ProjectStatuses.Published||p.PublishedAtUtc is null||p.PublishedBySubject!=ApprovedProjectPublication.SystemActor)
            return null;
        var v=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId&&x.VersionNumber==p.CurrentVersionNumber,ct);
        var a=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(v is null||!v.IsLocked||v.LockedAtUtc is null||v.FundingTargetCurrency!="IRR"||v.FundingTargetMinor is null or <=0
            ||a is null||a.ReviewedVersionNumber!=v.VersionNumber)return null;
        var digest=CompleteProjectPlan.BuildReview(v).PlanDigest;
        var key=projectId.ToString();
        var pub=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project"&&x.SubjectId==key
            &&x.Action==ApprovedProjectPublication.CompletedAction).Take(2).ToListAsync(ct);
        if(digest is null||pub.Count!=1||!DirectFundingReceiptCommands.MatchesPublication(pub[0],p,v,a,digest)
            ||await db.FundingCommitments.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct))return null;
        var receipts=await db.DirectFundingReceipts.AsNoTracking().Where(x=>x.ProjectId==projectId).OrderBy(x=>x.Id).ToListAsync(ct);
        var reservations=await db.DirectContributionReservations.AsNoTracking().Where(x=>x.ProjectId==projectId).OrderBy(x=>x.Id).ToListAsync(ct);
        var resolutions=await (from r in db.DirectReservationResolutions.AsNoTracking()
            join reservation in db.DirectContributionReservations.AsNoTracking() on r.ReservationId equals reservation.Id
            where reservation.ProjectId==projectId orderby r.ReservationId select r).ToListAsync(ct);
        if(receipts.Any(r=>r.ProjectVersionId!=v.Id||r.AssociationId!=a.AssociationId||r.OrganizationId!=a.RegisteredOrganizationId
                ||r.AmountRial<=0||r.ReceivedAtUtc<p.PublishedAtUtc.Value)
            ||reservations.Any(r=>r.ProjectVersionId!=v.Id||r.AssociationId!=a.AssociationId||r.OrganizationId!=a.RegisteredOrganizationId)
            ||reservations.Select(r=>r.FundingClosesAtUtc).Distinct().Count()>1)return null;
        var byReceipt=receipts.ToDictionary(r=>r.Id);
        var byReservation=reservations.ToDictionary(r=>r.Id);
        foreach(var resolution in resolutions)
        {
            var reservation=byReservation[resolution.ReservationId];
            if(resolution.ReceiptId is Guid rid&&(!byReceipt.TryGetValue(rid,out var receipt)
                ||receipt.ContributorRef!=reservation.ContributorRef||receipt.ContributorKind!=reservation.ContributorKind
                ||receipt.AccountRef!=reservation.AccountRef||receipt.AccountVerificationEventId!=reservation.AccountVerificationEventId
                ||receipt.AmountRial!=reservation.AmountRial||receipt.ReceivedAtUtc<reservation.ReservedAtUtc))return null;
        }
        var total=receipts.Sum(r=>(decimal)r.AmountRial);
        if(total>long.MaxValue)return null;
        var history=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ProjectId=projectId,VersionId=v.Id,PlanDigest=digest,a.AssociationId,a.RegisteredOrganizationId,
            PublicationId=pub[0].Id,p.PublishedAtUtc,Target=v.FundingTargetMinor.Value,
            Receipts=receipts.Select(r=>new{r.Id,r.AmountRial,r.TransactionFingerprint,r.AccountVerificationEventId,r.ReceivedAtUtc}),
            Reservations=reservations.Select(r=>new{r.Id,r.AmountRial,r.FundingClosesAtUtc,r.AccountVerificationEventId}),
            Resolutions=resolutions.Select(r=>new{r.ReservationId,r.CommandId,r.ReceiptId,r.EvidenceRef})
        })));
        var pendingResidual=await DirectResidualCapacity.ReadPendingAsync(db,projectId,v.Id,a.AssociationId,a.RegisteredOrganizationId,ct);
        if(pendingResidual is null)return null;
        var unresolvedCount=reservations.Count-resolutions.Count;
        if(pendingResidual.Value.Count>int.MaxValue-unresolvedCount)return null;
        return new(projectId,v.Id,a.AssociationId,a.RegisteredOrganizationId,digest,p.PublishedAtUtc.Value,
            v.FundingTargetMinor.Value,(long)total,unresolvedCount+pendingResidual.Value.Count,history,
            reservations.FirstOrDefault()?.FundingClosesAtUtc,receipts.Count==0?null:receipts.Max(r=>r.ReceivedAtUtc),
            pendingResidual.Value.Amount);
    }
}
