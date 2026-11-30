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

public sealed record DirectSettlementSnapshot(ExecutionPaymentIdentity Identity,Guid OperationalClosureAuditId,
    long ReceivedRial,long PaidRial,string HistoryDigest);
public sealed record RecordSettlementReportCommand(ExecutionPaymentIdentity Identity,Guid ReportId,string ReportDigest,Guid CommandId);
public sealed record VerifySettlementReportCommand(ExecutionPaymentIdentity Identity,Guid ReportAuditId,Guid CommandId);
public sealed record VerifiedSettlementEvidence(ExecutionPaymentIdentity Identity,Guid ReportId,string ReportDigest,
    string HistoryDigest,string ActorSubject,string EvidenceRef,FinancialSettlementFacts Facts);
public sealed record DirectSettlementReport(DirectSettlementSnapshot Snapshot,Guid ReportId,string ReportDigest,string EvidenceRef);
public sealed record DirectSettlementVerification(Guid ReportAuditId,DirectSettlementSnapshot Snapshot,Guid ReportId,string ReportDigest,string EvidenceRef);
public sealed record DirectSettlementResult(string Code,Guid? AuditId=null);

// Server-only evidence adapter: validates the exact report artifact, bank
// reconciliation and all obligations independently for the two human roles.
// No default implementation, external transfer or caller-provided facts.
public interface IDirectSettlementAdmission
{
    Task<VerifiedSettlementEvidence?> VerifyAsync(ClaimsPrincipal caller,DirectSettlementSnapshot snapshot,
        Guid reportId,string reportDigest,MoonDbContext db,CancellationToken ct);
}

public sealed class DirectFinancialSettlement(MoonDbContext db,IDirectSettlementAdmission admission)
{
    public const string ReportAction="finance.direct_settlement.reported";
    public const string VerifiedAction="finance.direct_settlement.verified";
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
        if(await HasSettlement(cmd.Identity.ProjectId,ct))return new("settlement_report_already_recorded");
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
        var rows=await Reports(cmd.Identity.ProjectId,ct);
        if(rows.Count!=1||rows[0].Id!=cmd.ReportAuditId)return new("settlement_report_changed");
        var report=ParseReport(rows[0],cmd.Identity);
        if(report is null||report.Snapshot!=snapshot)return new("settlement_report_stale");
        if(rows[0].ActorSubject==caller.FindFirstValue("sub"))return new("independent_settlement_reviewer_required");
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==cmd.Identity.ProjectId.ToString()&&x.Action==VerifiedAction,ct))
            return new("settlement_already_verified");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,snapshot,report.ReportId,report.ReportDigest,db,ct);
        if(!Matches(proof,caller,snapshot,report.ReportId,report.ReportDigest))return new("settlement_evidence_unverified");
        var blocker=FinancialSettlementBoundary.Blocker(proof!.Facts);
        if(blocker is not null)return new(blocker);
        var value=new DirectSettlementVerification(cmd.ReportAuditId,snapshot,report.ReportId,report.ReportDigest,proof.EvidenceRef);
        var id=await Append(caller,VerifiedAction,cmd.Identity,cmd.CommandId,value,ct);
        await tx.CommitAsync(ct);
        return new("verified",id);
    }

    public static async Task<DirectSettlementResult> ReadCurrentAsync(MoonDbContext db,ExecutionPaymentIdentity identity,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null)return new("transaction_required");
        var key=identity.ProjectId.ToString();
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==key
            &&(x.Action==ReportAction||x.Action==VerifiedAction)).ToListAsync(ct);
        if(rows.Count==0)return new("settlement_not_recorded");
        var reports=rows.Where(x=>x.Action==ReportAction).ToArray();
        var reviews=rows.Where(x=>x.Action==VerifiedAction).ToArray();
        if(reports.Length!=1||reviews.Length>1)return new("settlement_history_invalid");
        var report=ParseReport(reports[0],identity);
        var snapshot=await SnapshotAsync(db,identity,ct);
        if(report is null||snapshot is null||report.Snapshot!=snapshot)return new("settlement_history_stale");
        if(reviews.Length==0)return new("reported",reports[0].Id);
        try
        {
            var r=JsonSerializer.Deserialize<DirectSettlementVerification>(reviews[0].AfterJson??"null");
            if(r is null||r.ReportAuditId!=reports[0].Id||r.Snapshot!=snapshot||r.ReportId!=report.ReportId
                ||r.ReportDigest!=report.ReportDigest||!Evidence(r.EvidenceRef)||reviews[0].ActorSubject==reports[0].ActorSubject
                ||reviews[0].OrganizationId!=identity.OrganizationId.ToString()||reviews[0].SubjectType!="project"
                ||reviews[0].SubjectId!=key||!Evidence(reviews[0].ActorSubject))return new("settlement_history_invalid");
            return new("verified",reviews[0].Id);
        }
        catch(JsonException){return new("settlement_history_invalid");}
    }

    internal static async Task<bool> CanRecordAsync(MoonDbContext db, ExecutionPaymentIdentity identity, CancellationToken ct) =>
        db.Database.CurrentTransaction is not null && await SnapshotAsync(db, identity, ct) is not null;

    // Bounded initial path: completed execution, all recorded funds disbursed
    // under approved terms and no residual. Stopped projects, refunds, recoveries
    // and corrections need their own reconciled histories before settlement.
    private static async Task<DirectSettlementSnapshot?> SnapshotAsync(MoonDbContext db,ExecutionPaymentIdentity id,CancellationToken ct)
    {
        var key=id.ProjectId.ToString();
        var p=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id.ProjectId,ct);
        var v=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==id.ProjectId&&x.Id==id.VersionId,ct);
        var assoc=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==id.ProjectId,ct);
        if(p is null||v is null||!v.IsLocked||v.LockedAtUtc is null||v.FundingTargetMinor is null or <=0
            ||v.FundingTargetCurrency!="IRR"||assoc is null||assoc.AssociationId!=id.AssociationId
            ||assoc.RegisteredOrganizationId!=id.OrganizationId)return null;
        var plan=CompleteProjectPlan.BuildReview(v);
        if(!plan.StructurallyComplete||plan.PlanDigest!=id.PlanDigest||plan.Stages is null)return null;
        var closure=await DirectFundingClosure.ReadCurrentAsync(db,id.ProjectId,ct);
        if(closure.Code!="already_closed"||closure.Closure is null||closure.Closure.ReceivedRial!=v.FundingTargetMinor)return null;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,id.ProjectId,ct);
        if(redesign.Code!="ok"||(closure.Closure.Outcome==DirectFundingClosure.Full
            ?redesign.Last is not null||closure.Closure.VersionId!=v.Id
            :closure.Closure.Outcome!=DirectFundingClosure.Shortfall||redesign.Last?.Kind!=ShortfallRedesignCommands.Approved
                ||redesign.Last.VersionId!=v.Id||redesign.Last.ClosureAuditId!=closure.AuditId))return null;
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==key&&x.Action!=ReportAction&&x.Action!=VerifiedAction)
            .OrderBy(x=>x.Id).ToListAsync(ct);
        if(rows.Any(x=>x.Action=="execution.project.stopped"||x.Action.StartsWith("finance.correction.")
            ||x.Action.StartsWith("funding.residual.")))return null;
        var starts=rows.Where(x=>x.Action=="execution.start.authorized"&&x.SubjectType=="project"&&x.SubjectId==key).ToArray();
        var completed=rows.Where(x=>x.Action=="execution.operational_closed"&&x.SubjectType=="project"&&x.SubjectId==key).ToArray();
        if(starts.Length!=1||starts[0].Id!=id.StartAuditId||completed.Length!=1)return null;
        try
        {
            using var start=JsonDocument.Parse(starts[0].AfterJson??"null");
            var s=start.RootElement;
            if(s.GetProperty("VersionId").GetGuid()!=id.VersionId||s.GetProperty("PlanDigest").GetString()!=id.PlanDigest
                ||s.GetProperty("AssociationId").GetGuid()!=id.AssociationId||s.GetProperty("RegisteredOrganizationId").GetGuid()!=id.OrganizationId
                ||s.GetProperty("FundingClosureAuditId").GetGuid()!=closure.AuditId)return null;
            using var end=JsonDocument.Parse(completed[0].AfterJson??"null");
            var final=end.RootElement.GetProperty("identity").Deserialize<ReportIdentity>();
            if(final!=new ReportIdentity(id.ProjectId,id.VersionId,id.PlanDigest,null))return null;
            var stages=plan.Stages.Select(x=>(int?)x.Number).Append(null);
            foreach(var stage in stages)
            {
                var expected=new ReportIdentity(id.ProjectId,id.VersionId,id.PlanDigest,stage);
                var scope=key+":"+(stage?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"final");
                var events=new List<ApprovedReportEvent>();
                foreach(var row in rows.Where(x=>x.Action=="execution.report.recorded"&&x.SubjectType=="approved_report"&&x.SubjectId==scope))
                {
                    var ev=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
                    if(ev is null||ev.ActorSubject!=row.ActorSubject||row.OrganizationId!=p.OrganizationId.ToString())return null;
                    events.Add(ev);
                }
                var state=ApprovedReportingBoundary.Replay(expected,events.OrderBy(x=>x.Revision));
                if(state.State is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published))return null;
                if(stage is null&&events.Single(x=>x.Kind==ApprovedReportingBoundary.Approved).EventId!=end.RootElement.GetProperty("ApprovalEventId").GetGuid())return null;
            }
            if(await db.Set<ExecutionDisbursement>().AsNoTracking().AnyAsync(x=>x.ProjectId==id.ProjectId,ct))return null;
            var payments=new List<RecordedExecutionPayment>();
            var advances=new Dictionary<Guid,AdvancePaymentAuthorization>();
            foreach(var row in rows.Where(x=>x.Action==DirectExecutionPayments.PaymentAction||x.Action==DirectExecutionPayments.AdvanceAction))
            {
                if(row.OrganizationId!=id.OrganizationId.ToString())return null;
                if(row.Action==DirectExecutionPayments.AdvanceAction)
                {
                    var a=JsonSerializer.Deserialize<AdvancePaymentAuthorization>(row.AfterJson??"null");
                    if(a is null||a.Identity!=id||a.AmountRial<=0||a.AmountRial>a.TermLimitRial)return null;
                    advances.Add(row.Id,a);
                }
                else
                {
                    var pay=JsonSerializer.Deserialize<RecordedExecutionPayment>(row.AfterJson??"null");
                    if(pay is null||pay.Identity!=id||pay.StartupOrganizationId!=p.OrganizationId||pay.AmountRial<=0
                        ||pay.StageOffsetRial<0||row.SubjectId!=pay.TransactionFingerprint||row.SubjectType!="execution_bank_transaction"
                        ||!Evidence(pay.EvidenceRef)||!Evidence(pay.ReconciliationEvidenceRef))return null;
                    payments.Add(pay);
                }
            }
            if(payments.Select(x=>x.TransactionFingerprint).Distinct().Count()!=payments.Count
                ||payments.Any(x=>x.AdvanceAuditId is Guid aid&&!advances.ContainsKey(aid))
                ||advances.Any(a=>payments.Where(x=>x.AdvanceAuditId==a.Key).Sum(x=>(decimal)x.AmountRial)!=a.Value.AmountRial))return null;
            var paid=payments.Sum(x=>(decimal)x.AmountRial);
            if(paid!=closure.Closure.ReceivedRial)return null;
            var digest=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {Identity=id,FundingHistory=closure.Closure.HistoryDigest,Rows=rows.Select(x=>new{x.Id,x.Action,x.SubjectType,x.SubjectId,
                x.ActorSubject,x.OrganizationId,x.CorrelationId,x.OccurredAtUtc,x.BeforeJson,x.AfterJson})})));
            return new(id,completed[0].Id,closure.Closure.ReceivedRial,(long)paid,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException){return null;}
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
    private Task<bool> HasSettlement(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==id.ToString()
        &&(x.Action==ReportAction||x.Action==VerifiedAction),ct);
    private Task<List<AuditEvent>> Reports(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==id.ToString()
        &&x.Action==ReportAction).Take(2).ToListAsync(ct);
    private Task<bool> CommandExists(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.CorrelationId==id.ToString("D"),ct);
    private Task<int> LockProject(Guid id,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id} FOR UPDATE",ct);
    private Task<Guid> Append<T>(ClaimsPrincipal caller,string action,ExecutionPaymentIdentity id,Guid cmd,T value,CancellationToken ct)=>
        new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!,action,"project",id.ProjectId.ToString(),cmd.ToString("D"),
            OrganizationId:id.OrganizationId.ToString(),ProjectId:id.ProjectId.ToString(),AfterJson:JsonSerializer.Serialize(value)),ct);
    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private static bool Valid(ExecutionPaymentIdentity id)=>id.ProjectId!=Guid.Empty&&id.VersionId!=Guid.Empty&&id.AssociationId!=Guid.Empty
        &&id.OrganizationId!=Guid.Empty&&id.StartAuditId!=Guid.Empty&&ApprovedReportingBoundary.ValidDigest(id.PlanDigest);
}
