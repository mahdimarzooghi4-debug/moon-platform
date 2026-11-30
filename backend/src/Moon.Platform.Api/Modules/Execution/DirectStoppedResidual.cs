using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ResidualReconciliationCommand(Guid ProjectId,Guid OrganizationId,Guid StopAuditId,Guid CommandId);
public sealed record ResidualFinancialBaseline(Guid ProjectId,Guid OrganizationId,Guid StopAuditId,long ReceivedRial,
    string HistoryDigest,IReadOnlyList<ReconciledContributorShare> Contributors);
public sealed record VerifiedResidualReconciliation(Guid CommandId,Guid ProjectId,Guid OrganizationId,Guid StopAuditId,
    string HistoryDigest,long ReceivedRial,long DistributableRial,bool HistoryComplete,bool ObligationsResolved,
    string ActorSubject,string EvidenceRef);
public sealed record RecordedResidualShare(string ContributorRef,string Numerator,string Denominator,long? WholeRial);
public sealed record RecordedResidualReconciliation(Guid ProjectId,Guid OrganizationId,Guid StopAuditId,long ReceivedRial,
    long DistributableRial,string HistoryDigest,string EvidenceRef,IReadOnlyList<RecordedResidualShare> Shares);
public sealed record ResidualReconciliationResult(string Code,Guid? AuditId=null,RecordedResidualReconciliation? Record=null);

// The bank/obligations reconciliation is authoritative, external to this
// command. It must establish actual remaining funds and recovery/obligation
// resolution. Neither a caller amount nor an inferred cost formula is proof.
public interface IStoppedResidualAdmission
{
    Task<VerifiedResidualReconciliation?> VerifyAsync(ClaimsPrincipal caller,ResidualReconciliationCommand cmd,
        ResidualFinancialBaseline baseline,MoonDbContext db,CancellationToken ct);
}

// Internal obligation. Sending requires verified publication, recipient contact and an approved template.
public sealed record StoppedProjectChoiceSmsObligation(Guid ProjectId, Guid StopAuditId, Guid ReconciliationAuditId,
    string ContributorRef, string RelativePath);

public sealed class DirectStoppedResidual(MoonDbContext db,IStoppedResidualAdmission admission)
{
    public const string Action="funding.residual.reconciled";
    public const string ChoiceSmsEventType = "StoppedProjectChoiceSmsRequested";

    public async Task<ResidualReconciliationResult> RecordAsync(ClaimsPrincipal caller,ResidualReconciliationCommand cmd,
        CancellationToken ct=default)
    {
        if(cmd.ProjectId==Guid.Empty||cmd.OrganizationId==Guid.Empty||cmd.StopAuditId==Guid.Empty||cmd.CommandId==Guid.Empty)
            return new("invalid_residual_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(cmd.OrganizationId),cmd.OrganizationId,"finance.settlement.record",ct);
        if(!auth.Allowed)return new("residual_organization_authority_required");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={cmd.ProjectId} FOR UPDATE",ct);
        var baseline=await ReadBaselineAsync(db,cmd.ProjectId,cmd.OrganizationId,cmd.StopAuditId,ct);
        if(baseline is null)return new("residual_financial_history_unverified");
        var existing=await ReadRecordedAsync(db,baseline,ct);
        if (existing.Code == "already_reconciled" && existing.AuditId is Guid existingId
            && existing.Record is { } existingRecord)
        {
            await EnqueuePublishedChoiceSmsAsync(db, existingRecord, existingId, ct);
            await tx.CommitAsync(ct);
            return existing;
        }
        if(existing.Code!="residual_not_recorded")return existing;
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.CorrelationId==cmd.CommandId.ToString("D"),ct))
            return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,cmd,baseline,db,ct);
        if(proof is null||proof.CommandId!=cmd.CommandId||proof.ProjectId!=cmd.ProjectId||proof.OrganizationId!=cmd.OrganizationId
            ||proof.StopAuditId!=cmd.StopAuditId||proof.HistoryDigest!=baseline.HistoryDigest||proof.ReceivedRial!=baseline.ReceivedRial
            ||!proof.HistoryComplete||!proof.ObligationsResolved||proof.ActorSubject!=caller.FindFirstValue("sub")
            ||!Evidence(proof.EvidenceRef)||proof.DistributableRial<0||proof.DistributableRial>baseline.ReceivedRial)
            return new("residual_evidence_unverified");
        var record=BuildRecord(baseline,proof.DistributableRial,proof.EvidenceRef);
        var key=cmd.ProjectId.ToString();
        var id=await new AuditWriter(db).AppendAsync(new AuditWriteRequest(proof.ActorSubject,Action,"project",key,
            cmd.CommandId.ToString("D"),OrganizationId:cmd.OrganizationId.ToString(),ProjectId:key,
            AfterJson:JsonSerializer.Serialize(record)),ct);
        await EnqueuePublishedChoiceSmsAsync(db, record, id, ct);
        await tx.CommitAsync(ct);
        return new("reconciled",id,record);
    }

    internal static async Task EnqueuePublishedChoiceSmsAsync(MoonDbContext db, RecordedResidualReconciliation record,
        Guid reconciliationId, CancellationToken ct)
    {
        if (!await StoppagePublication.HasRecordedPublicationAsync(db, record.ProjectId, record.StopAuditId, ct)) return;
        var writer = new OutboxWriter(db);
        var project = record.ProjectId.ToString("D");
        foreach (var share in record.Shares.Where(share => share.WholeRial is > 0))
        {
            var obligation = new StoppedProjectChoiceSmsObligation(record.ProjectId, record.StopAuditId, reconciliationId,
                share.ContributorRef, $"/projects/{project}/residual-choice");
            await writer.EnqueueAsync(new(ChoiceSmsEventType, "stopped_project", project,
                $"{ChoiceSmsEventType}:{record.StopAuditId:D}:{share.ContributorRef}",
                JsonSerializer.Serialize(obligation), reconciliationId.ToString("D")), ct);
        }
    }

    // Readers must hold the same project lock in a transaction. A later actual
    // receipt/payment or financial correction invalidates the old snapshot.
    public static async Task<ResidualReconciliationResult> ReadCurrentAsync(MoonDbContext db,Guid projectId,
        Guid organizationId,Guid stopAuditId,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null)return new("transaction_required");
        var baseline=await ReadBaselineAsync(db,projectId,organizationId,stopAuditId,ct);
        return baseline is null?new("residual_financial_history_unverified"):await ReadRecordedAsync(db,baseline,ct);
    }

    private static RecordedResidualReconciliation BuildRecord(ResidualFinancialBaseline b,long amount,string evidence)
    {
        var shares=ResidualShareBoundary.Calculate(new ResidualShareSnapshot(b.ProjectId,b.OrganizationId,b.StopAuditId,
            evidence,b.ReceivedRial,amount,true,true,b.Contributors));
        return new(b.ProjectId,b.OrganizationId,b.StopAuditId,b.ReceivedRial,amount,b.HistoryDigest,evidence,
            shares.Select(s=>new RecordedResidualShare(s.ContributorRef,s.Numerator.ToString(CultureInfo.InvariantCulture),
                s.Denominator.ToString(CultureInfo.InvariantCulture),s.WholeRial)).ToArray());
    }

    private static async Task<ResidualReconciliationResult> ReadRecordedAsync(MoonDbContext db,ResidualFinancialBaseline b,CancellationToken ct)
    {
        var key=b.ProjectId.ToString();
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==key&&x.Action==Action).Take(2).ToListAsync(ct);
        if(rows.Count==0)return new("residual_not_recorded");
        if(rows.Count!=1)return new("residual_history_ambiguous");
        try
        {
            var r=JsonSerializer.Deserialize<RecordedResidualReconciliation>(rows[0].AfterJson??"null");
            if(r is null||r.ProjectId!=b.ProjectId||r.OrganizationId!=b.OrganizationId||r.StopAuditId!=b.StopAuditId
                ||r.ReceivedRial!=b.ReceivedRial||r.HistoryDigest!=b.HistoryDigest||r.DistributableRial<0
                ||r.DistributableRial>b.ReceivedRial||!Evidence(r.EvidenceRef)||!Evidence(rows[0].ActorSubject)
                ||rows[0].OrganizationId!=b.OrganizationId.ToString()||rows[0].SubjectType!="project"||rows[0].SubjectId!=key
                ||!BuildRecord(b,r.DistributableRial,r.EvidenceRef).Shares.SequenceEqual(r.Shares))
                return new("residual_history_stale");
            return new("already_reconciled",rows[0].Id,r);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or OverflowException or ArgumentException)
        {return new("residual_history_invalid");}
    }

    private static async Task<ResidualFinancialBaseline?> ReadBaselineAsync(MoonDbContext db,Guid projectId,Guid orgId,
        Guid stopId,CancellationToken ct)
    {
        var funding=await DirectFundingClosure.ReadSnapshotAsync(db,projectId,ct);
        if(funding is null||funding.OrganizationId!=orgId||funding.ReceivedRial<=0||funding.UnresolvedReservations!=0
            ||funding.ReceivedRial>funding.TargetRial)return null;
        var key=projectId.ToString();
        var stops=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==key&&x.Action=="execution.project.stopped").Take(2).ToListAsync(ct);
        if(stops.Count!=1||stops[0].Id!=stopId||stops[0].SubjectType!="project"||stops[0].SubjectId!=key)return null;
        var project=await db.Projects.AsNoTracking().SingleAsync(x=>x.Id==projectId,ct);
        if(stops[0].OrganizationId!=project.OrganizationId.ToString()||!Evidence(stops[0].ActorSubject))return null;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,projectId,ct);
        if(redesign.Code!="ok")return null;
        var approved=redesign.Last?.Kind==ShortfallRedesignCommands.Approved?redesign.Last:null;
        try
        {
            using var doc=JsonDocument.Parse(stops[0].AfterJson??"null");
            var s=doc.RootElement;
            if(s.GetProperty("VersionId").GetGuid()!=(approved?.VersionId??funding.VersionId)
                ||s.GetProperty("PlanDigest").GetString()!=(approved?.PlanDigest??funding.PlanDigest)
                ||s.GetProperty("AssociationId").GetGuid()!=funding.AssociationId
                ||s.GetProperty("RegisteredOrganizationId").GetGuid()!=orgId
                ||s.GetProperty("ApprovedStopReportRef").GetGuid()==Guid.Empty
                ||!ApprovedReportingBoundary.ValidDigest(s.GetProperty("ApprovedPublicReportDigest").GetString()))return null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return null;}
        if(await db.Set<ExecutionDisbursement>().AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==key&&x.Action=="execution.operational_closed",ct))return null;
        var receipts=await db.DirectFundingReceipts.AsNoTracking().Where(x=>x.ProjectId==projectId).OrderBy(x=>x.Id).ToListAsync(ct);
        if(receipts.Any(x=>x.ContributorRef==Guid.Empty||x.ContributorKind is not ("COMPANY" or "INDIVIDUAL")
            ||x.ReceivedAtUtc>=stops[0].OccurredAtUtc))return null;
        var shares=receipts.GroupBy(x=>x.ContributorKind+":"+x.ContributorRef.ToString("D"),StringComparer.Ordinal)
            .OrderBy(x=>x.Key,StringComparer.Ordinal).Select(g=>new ReconciledContributorShare(g.Key,g.Sum(x=>x.AmountRial))).ToArray();
        if(shares.Sum(x=>x.ContributionRial)!=funding.ReceivedRial)return null;
        // The initial snapshot is not a general settlement engine. It cannot
        // silently interpret additional refund/transfer/correction histories.
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==key&&
            (x.Action==DirectExecutionPayments.AdvanceAction||x.Action==DirectExecutionPayments.PaymentAction
                ||x.Action=="execution.start.authorized")).OrderBy(x=>x.Id).ToListAsync(ct);
        var digest=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Funding=funding.HistoryDigest,Stop=stops[0].AfterJson,StopId=stopId,Receipts=receipts,Execution=rows.Select(x=>new
            {x.Id,x.Action,x.ActorSubject,x.OrganizationId,x.SubjectId,x.OccurredAtUtc,x.AfterJson})})));
        return new(projectId,orgId,stopId,funding.ReceivedRial,digest,shares);
    }
    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
}
