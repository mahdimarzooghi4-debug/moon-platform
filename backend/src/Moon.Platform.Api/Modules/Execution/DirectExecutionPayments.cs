using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ExecutionPaymentIdentity(Guid ProjectId,Guid VersionId,string PlanDigest,Guid AssociationId,
    Guid OrganizationId,Guid StartAuditId);
public sealed record AuthorizeAdvanceCommand(ExecutionPaymentIdentity Identity,Guid TermId,int? StageSequence,
    long AmountRial,Guid CommandId);
public sealed record RecordExecutionPaymentCommand(ExecutionPaymentIdentity Identity,Guid? AdvanceAuditId,int? StageSequence,
    Guid EvidenceId,Guid CommandId);
public sealed record VerifiedAdvanceTerms(Guid CommandId,ExecutionPaymentIdentity Identity,Guid TermId,int? StageSequence,
    long RequestedRial,long TermLimitRial,string TermsDigest,string EvidenceRef,bool ConditionsFulfilled);
public sealed record VerifiedExecutionPayment(Guid CommandId,Guid EvidenceId,ExecutionPaymentIdentity Identity,
    Guid? AdvanceAuditId,int? StageSequence,Guid StartupOrganizationId,long AmountRial,long StageOffsetRial,
    Guid AccountRef,Guid AccountVerificationEventId,DateTimeOffset PaidAtUtc,string TransactionFingerprint,
    string EvidenceRef,string ReconciliationEvidenceRef,string ActorSubject);
public sealed record AdvancePaymentAuthorization(ExecutionPaymentIdentity Identity,Guid TermId,int? StageSequence,
    long AmountRial,long TermLimitRial,string TermsDigest,string EvidenceRef);
public sealed record RecordedExecutionPayment(ExecutionPaymentIdentity Identity,Guid? AdvanceAuditId,int? StageSequence,
    Guid StartupOrganizationId,long AmountRial,long StageOffsetRial,Guid? PerformanceApprovalEventId,
    Guid AccountRef,Guid AccountVerificationEventId,DateTimeOffset PaidAtUtc,string TransactionFingerprint,
    string EvidenceRef,string ReconciliationEvidenceRef);
public sealed record ExecutionPaymentResult(string Code,Guid? AuditId=null);

// Trusted server adapters resolve exact approved terms, conditions, offset treatment,
// authoritative bank evidence and recipient. No inferred percentage, payment API,
// caller-supplied evidence flag or runtime registration in this package.
public interface IExecutionPaymentAdmission
{
    Task<VerifiedAdvanceTerms?> VerifyAdvanceAsync(ClaimsPrincipal caller,AuthorizeAdvanceCommand command,
        MoonDbContext db,CancellationToken ct);
    Task<VerifiedExecutionPayment?> VerifyPaymentAsync(ClaimsPrincipal caller,RecordExecutionPaymentCommand command,
        MoonDbContext db,CancellationToken ct);
}

public sealed class DirectExecutionPayments(MoonDbContext db,IExecutionPaymentAdmission admission)
{
    public const string AdvanceAction="execution.direct_advance.authorized";
    public const string PaymentAction="execution.direct_payment.reconciled";
    private sealed record Baseline(Project Project,SubmittedPlanReview Plan,long BudgetRial);
    private sealed record History(List<(Guid Id,AdvancePaymentAuthorization Value)> Advances,List<RecordedExecutionPayment> Payments);

    public async Task<ExecutionPaymentResult> AuthorizeAdvanceAsync(ClaimsPrincipal caller,AuthorizeAdvanceCommand cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Identity)||cmd.TermId==Guid.Empty||cmd.CommandId==Guid.Empty||cmd.AmountRial<=0||cmd.StageSequence is <=0)
            return new("invalid_advance_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,"project.advance.authorize",ct))
            return new("aineh_authority_required");
        await LockProject(cmd.Identity.ProjectId,ct);
        var baseline=await ReadBaselineAsync(cmd.Identity,ct);
        if(baseline is null)return new("execution_baseline_unverified");
        if(cmd.StageSequence is int seq&&!baseline.Plan.Stages!.Any(s=>s.Number==seq))return new("stage_not_approved");
        if(await IsStoppedOrClosed(cmd.Identity.ProjectId,ct))return new("advance_unavailable");
        var history=await ReadHistoryAsync(cmd.Identity,ct);
        if(history is null)return new("payment_history_invalid");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAdvanceAsync(caller,cmd,db,ct);
        if(proof is null||proof.CommandId!=cmd.CommandId||proof.Identity!=cmd.Identity||proof.TermId!=cmd.TermId
            ||proof.StageSequence!=cmd.StageSequence||proof.RequestedRial!=cmd.AmountRial||!proof.ConditionsFulfilled
            ||proof.TermLimitRial<=0||!ApprovedReportingBoundary.ValidDigest(proof.TermsDigest)||!Evidence(proof.EvidenceRef))
            return new("advance_terms_unverified");
        var same=history.Advances.Where(a=>a.Value.TermId==cmd.TermId).Select(a=>a.Value).ToArray();
        if(same.Any(a=>a.TermsDigest!=proof.TermsDigest||a.TermLimitRial!=proof.TermLimitRial||a.StageSequence!=cmd.StageSequence)
            ||history.Advances.Any(a=>a.Value.TermId!=cmd.TermId&&a.Value.TermsDigest==proof.TermsDigest))
            return new("advance_terms_changed");
        var prior=same.Sum(a=>(decimal)a.AmountRial);
        var allocated=Allocated(history);
        if(prior>proof.TermLimitRial||allocated>baseline.BudgetRial||proof.TermLimitRial>baseline.BudgetRial
            ||cmd.AmountRial>proof.TermLimitRial-prior||cmd.AmountRial>baseline.BudgetRial-allocated)
            return new("advance_capacity_exceeded");
        var value=new AdvancePaymentAuthorization(cmd.Identity,cmd.TermId,cmd.StageSequence,cmd.AmountRial,
            proof.TermLimitRial,proof.TermsDigest,proof.EvidenceRef);
        var id=await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!,AdvanceAction,
            "execution_advance",cmd.CommandId.ToString("D"),cmd.CommandId.ToString("D"),OrganizationId:cmd.Identity.OrganizationId.ToString(),
            ProjectId:cmd.Identity.ProjectId.ToString(),AfterJson:JsonSerializer.Serialize(value)),ct);
        await tx.CommitAsync(ct);
        return new("authorized",id);
    }

    public async Task<ExecutionPaymentResult> RecordAsync(ClaimsPrincipal caller,RecordExecutionPaymentCommand cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Identity)||cmd.CommandId==Guid.Empty||cmd.EvidenceId==Guid.Empty||cmd.AdvanceAuditId==Guid.Empty
            ||cmd.StageSequence is <=0||(cmd.AdvanceAuditId is null&&cmd.StageSequence is null))
            return new("invalid_payment_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var authority=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(cmd.Identity.OrganizationId),cmd.Identity.OrganizationId,"finance.payout.record",ct);
        if(!authority.Allowed)return new("payout_authority_required");
        await LockProject(cmd.Identity.ProjectId,ct);
        var baseline=await ReadBaselineAsync(cmd.Identity,ct);
        if(baseline is null)return new("execution_baseline_unverified");
        var history=await ReadHistoryAsync(cmd.Identity,ct);
        if(history is null)return new("payment_history_invalid");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyPaymentAsync(caller,cmd,db,ct);
        if(proof is null||proof.CommandId!=cmd.CommandId||proof.EvidenceId!=cmd.EvidenceId||proof.Identity!=cmd.Identity
            ||proof.AdvanceAuditId!=cmd.AdvanceAuditId||proof.StageSequence!=cmd.StageSequence||proof.StartupOrganizationId!=baseline.Project.OrganizationId
            ||proof.ActorSubject!=caller.FindFirstValue("sub")||proof.AmountRial<=0||proof.StageOffsetRial<0
            ||proof.AccountRef==Guid.Empty||proof.AccountVerificationEventId==Guid.Empty||proof.PaidAtUtc.Offset!=TimeSpan.Zero
            ||proof.PaidAtUtc>DateTimeOffset.UtcNow||!ApprovedReportingBoundary.ValidDigest(proof.TransactionFingerprint)
            ||!Evidence(proof.EvidenceRef)||!Evidence(proof.ReconciliationEvidenceRef))
            return new("payment_evidence_unverified");
        var accountEvents=await db.OfficialAccountEvents.AsNoTracking().Where(x=>x.OrganizationId==cmd.Identity.OrganizationId)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        RecordedOfficialAccount account;
        try{account=OfficialAccountHistory.Replay(cmd.Identity.OrganizationId,accountEvents.TakeWhile(x=>x.OccurredAtUtc<=proof.PaidAtUtc));}
        catch(Exception e) when(e is InvalidOperationException or OverflowException){return new("account_history_invalid");}
        if(accountEvents.Zip(accountEvents.Skip(1),(a,b)=>a.OccurredAtUtc>b.OccurredAtUtc).Any(x=>x)
            ||account.AccountRef!=proof.AccountRef||account.VerificationEventId!=proof.AccountVerificationEventId)
            return new("payout_account_unverified");
        var start=await db.AuditEvents.AsNoTracking().SingleAsync(x=>x.Id==cmd.Identity.StartAuditId,ct);
        if(proof.PaidAtUtc<start.OccurredAtUtc)return new("payment_before_authorization");
        var terminal=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project"&&x.SubjectId==cmd.Identity.ProjectId.ToString()
            &&x.Action=="execution.project.stopped").Select(x=>(DateTimeOffset?)x.OccurredAtUtc).MinAsync(ct);
        if(terminal is DateTimeOffset stopped&&proof.PaidAtUtc>=stopped)return new("stopped_payment_requires_review");
        Guid? reportApproval=null;
        if(cmd.AdvanceAuditId is Guid aid)
        {
            var match=history.Advances.SingleOrDefault(a=>a.Id==aid);
            if(match.Value is null||match.Value.StageSequence!=cmd.StageSequence||proof.StageOffsetRial!=0)
                return new("advance_authorization_unverified");
            var authorizedAt=await db.AuditEvents.AsNoTracking().Where(x=>x.Id==aid).Select(x=>x.OccurredAtUtc).SingleAsync(ct);
            if(proof.PaidAtUtc<authorizedAt)return new("payment_before_authorization");
            var prior=history.Payments.Where(x=>x.AdvanceAuditId==aid).Sum(x=>(decimal)x.AmountRial);
            if(proof.AmountRial>match.Value.AmountRial-prior)return new("advance_payment_capacity_exceeded");
        }
        else
        {
            var stage=baseline.Plan.Stages!.SingleOrDefault(s=>s.Number==cmd.StageSequence);
            if(stage is null||!long.TryParse(stage.ProposedPaymentRial,NumberStyles.None,CultureInfo.InvariantCulture,out var gross))
                return new("stage_payment_terms_unverified");
            var approved=await ReadStageApproval(cmd.Identity,stage.Number,ct);
            if(approved is null)return new("stage_performance_approval_required");
            if(proof.PaidAtUtc<approved.Value.At)return new("payment_before_authorization");
            reportApproval=approved.Value.EventId;
            var prior=history.Payments.Where(x=>x.AdvanceAuditId is null&&x.StageSequence==stage.Number).ToArray();
            if(prior.Any(x=>x.StageOffsetRial!=proof.StageOffsetRial||x.PerformanceApprovalEventId!=reportApproval))
                return new("stage_payment_terms_changed");
            var offsetOther=history.Payments.Where(x=>x.AdvanceAuditId is null&&x.StageSequence!=stage.Number)
                .GroupBy(x=>x.StageSequence).Sum(g=>(decimal)g.First().StageOffsetRial);
            var paidAdvances=history.Payments.Where(x=>x.AdvanceAuditId is not null).Sum(x=>(decimal)x.AmountRial);
            if(proof.StageOffsetRial>gross||offsetOther+proof.StageOffsetRial>paidAdvances
                ||proof.AmountRial>gross-proof.StageOffsetRial-prior.Sum(x=>(decimal)x.AmountRial)
                ||proof.AmountRial>baseline.BudgetRial-Allocated(history))return new("stage_payment_capacity_exceeded");
        }
        // Serialize the bank fingerprint across receipts, execution payments and residual returns.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.direct-receipt:"+proof.TransactionFingerprint},0))",ct);
        if(await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.TransactionFingerprint==proof.TransactionFingerprint,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>(x.Action==PaymentAction||x.Action==DirectResidualDisposition.ReturnAction)&&x.SubjectType=="execution_bank_transaction"
                &&x.SubjectId==proof.TransactionFingerprint,ct))return new("bank_transaction_already_recorded");
        var value=new RecordedExecutionPayment(cmd.Identity,cmd.AdvanceAuditId,cmd.StageSequence,proof.StartupOrganizationId,
            proof.AmountRial,proof.StageOffsetRial,reportApproval,proof.AccountRef,proof.AccountVerificationEventId,
            proof.PaidAtUtc,proof.TransactionFingerprint,proof.EvidenceRef,proof.ReconciliationEvidenceRef);
        var id=await new AuditWriter(db).AppendAsync(new AuditWriteRequest(proof.ActorSubject,PaymentAction,
            "execution_bank_transaction",proof.TransactionFingerprint,cmd.CommandId.ToString("D"),
            OrganizationId:cmd.Identity.OrganizationId.ToString(),ProjectId:cmd.Identity.ProjectId.ToString(),
            AfterJson:JsonSerializer.Serialize(value)),ct);
        await tx.CommitAsync(ct);
        return new("recorded",id);
    }

    private async Task<Baseline?> ReadBaselineAsync(ExecutionPaymentIdentity identity,CancellationToken ct)
    {
        var p=await db.Projects.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==identity.ProjectId,ct);
        var v=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==identity.VersionId&&x.ProjectId==identity.ProjectId,ct);
        var a=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==identity.ProjectId,ct);
        if(p is null||p.Status!=ProjectStatuses.Published||v is null||!v.IsLocked||v.LockedAtUtc is null
            ||v.FundingTargetMinor is null or <=0||v.FundingTargetCurrency!="IRR"||a is null
            ||a.AssociationId!=identity.AssociationId||a.RegisteredOrganizationId!=identity.OrganizationId)return null;
        var plan=CompleteProjectPlan.BuildReview(v);
        if(!plan.StructurallyComplete||plan.PlanDigest!=identity.PlanDigest||plan.Stages is null)return null;
        var starts=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project"&&x.SubjectId==p.Id.ToString()
            &&x.Action=="execution.start.authorized").Take(2).ToListAsync(ct);
        if(starts.Count!=1||starts[0].Id!=identity.StartAuditId||starts[0].ProjectId!=p.Id.ToString()
            ||starts[0].OrganizationId!=p.OrganizationId.ToString())return null;
        Guid closureId;
        try
        {
            using var doc=JsonDocument.Parse(starts[0].AfterJson??"null");var r=doc.RootElement;
            if(r.ValueKind!=JsonValueKind.Object||r.GetProperty("VersionId").GetGuid()!=identity.VersionId
                ||r.GetProperty("PlanDigest").GetString()!=identity.PlanDigest||r.GetProperty("AssociationId").GetGuid()!=identity.AssociationId
                ||r.GetProperty("RegisteredOrganizationId").GetGuid()!=identity.OrganizationId
                ||r.GetProperty("ApprovedBudgetRial").GetInt64()!=v.FundingTargetMinor.Value
                ||r.GetProperty("VerifiedReconciledRial").GetInt64()!=v.FundingTargetMinor.Value)return null;
            closureId=r.GetProperty("FundingClosureAuditId").GetGuid();
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return null;}
        var closure=await DirectFundingClosure.ReadCurrentAsync(db,p.Id,ct);
        if(closure.Code!="already_closed"||closure.AuditId!=closureId||closure.Closure is null||closure.Closure.ReceivedRial!=v.FundingTargetMinor)return null;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,p.Id,ct);
        if(redesign.Code!="ok"||(closure.Closure.Outcome==DirectFundingClosure.Full
            ?redesign.Last is not null||closure.Closure.VersionId!=v.Id
            :closure.Closure.Outcome!=DirectFundingClosure.Shortfall||redesign.Last?.Kind!=ShortfallRedesignCommands.Approved
                ||redesign.Last.VersionId!=v.Id||redesign.Last.ClosureAuditId!=closureId))return null;
        if(await db.Set<ExecutionDisbursement>().AsNoTracking().AnyAsync(x=>x.ProjectId==p.Id,ct))return null;
        return new(p,plan,v.FundingTargetMinor.Value);
    }

    private async Task<History?> ReadHistoryAsync(ExecutionPaymentIdentity identity,CancellationToken ct)
    {
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.ProjectId==identity.ProjectId.ToString()
            &&(x.Action==AdvanceAction||x.Action==PaymentAction)).ToListAsync(ct);
        var h=new History([],[]);
        try
        {
            foreach(var row in rows)
            {
                if(row.OrganizationId!=identity.OrganizationId.ToString()||!Evidence(row.ActorSubject))return null;
                if(row.Action==AdvanceAction)
                {
                    var a=JsonSerializer.Deserialize<AdvancePaymentAuthorization>(row.AfterJson??"null");
                    if(a is null||a.Identity!=identity||a.AmountRial<=0||a.TermLimitRial<a.AmountRial||a.TermId==Guid.Empty
                        ||a.StageSequence is <=0||!ApprovedReportingBoundary.ValidDigest(a.TermsDigest)||!Evidence(a.EvidenceRef))return null;
                    h.Advances.Add((row.Id,a));
                }
                else
                {
                    var p=JsonSerializer.Deserialize<RecordedExecutionPayment>(row.AfterJson??"null");
                    if(p is null||p.Identity!=identity||p.AmountRial<=0||p.StageOffsetRial<0
                        ||row.SubjectType!="execution_bank_transaction"||row.SubjectId!=p.TransactionFingerprint
                        ||!ApprovedReportingBoundary.ValidDigest(p.TransactionFingerprint)||!Evidence(p.EvidenceRef)
                        ||!Evidence(p.ReconciliationEvidenceRef)||p.StageSequence is <=0)return null;
                    h.Payments.Add(p);
                }
            }
            if(h.Payments.GroupBy(x=>x.TransactionFingerprint).Any(g=>g.Count()!=1)
                ||h.Payments.Any(x=>x.AdvanceAuditId is Guid aid&&!h.Advances.Any(a=>a.Id==aid))
                ||h.Payments.Where(x=>x.AdvanceAuditId is not null).GroupBy(x=>x.AdvanceAuditId)
                    .Any(g=>g.Sum(x=>(decimal)x.AmountRial)>h.Advances.Single(a=>a.Id==g.Key).Value.AmountRial))return null;
            return h;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or OverflowException){return null;}
    }

    private async Task<(Guid EventId,DateTimeOffset At)?> ReadStageApproval(ExecutionPaymentIdentity id,int stage,CancellationToken ct)
    {
        var identity=new ReportIdentity(id.ProjectId,id.VersionId,id.PlanDigest,stage);
        var scope=id.ProjectId.ToString()+":"+stage.ToString(CultureInfo.InvariantCulture);
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="approved_report"&&x.SubjectId==scope
            &&x.Action=="execution.report.recorded").ToListAsync(ct);
        try
        {
            var events=new List<(ApprovedReportEvent Event,DateTimeOffset At)>();
            foreach(var row in rows)
            {
                var e=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
                if(e is null||e.ActorSubject!=row.ActorSubject||row.ProjectId!=id.ProjectId.ToString())return null;
                events.Add((e,row.OccurredAtUtc));
            }
            var state=ApprovedReportingBoundary.Replay(identity,events.OrderBy(x=>x.Event.Revision).Select(x=>x.Event));
            if(state.State is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published))return null;
            var approved=events.Single(x=>x.Event.Kind==ApprovedReportingBoundary.Approved);
            return(approved.Event.EventId,approved.At);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or OverflowException){return null;}
    }

    private static decimal Allocated(History h)=>h.Advances.Sum(a=>(decimal)a.Value.AmountRial)
        +h.Payments.Where(x=>x.AdvanceAuditId is null).Sum(x=>(decimal)x.AmountRial);
    private Task<bool> CommandExists(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.CorrelationId==id.ToString("D"),ct);
    private Task<bool> IsStoppedOrClosed(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="project"
        &&x.SubjectId==id.ToString()&&(x.Action=="execution.project.stopped"||x.Action=="execution.operational_closed"),ct);
    private Task<int> LockProject(Guid id,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id} FOR UPDATE",ct);
    private static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private static bool Valid(ExecutionPaymentIdentity x)=>x.ProjectId!=Guid.Empty&&x.VersionId!=Guid.Empty&&x.AssociationId!=Guid.Empty
        &&x.OrganizationId!=Guid.Empty&&x.StartAuditId!=Guid.Empty&&ApprovedReportingBoundary.ValidDigest(x.PlanDigest);
}

