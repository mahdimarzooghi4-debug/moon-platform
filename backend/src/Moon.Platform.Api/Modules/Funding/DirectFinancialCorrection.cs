using System.Security.Claims;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record CorrectionTarget(Guid ProjectId,Guid OrganizationId,string Kind,Guid RecordId);
public sealed record CorrectionBaseline(CorrectionTarget Target,long OriginalAmountRial,string OriginalDigest);
public sealed record RequestFinancialCorrection(CorrectionTarget Target,long ExpectedAmountRial,long CorrectedAmountRial,
    string Reason,Guid EvidenceId,Guid CommandId);
public sealed record ApproveFinancialCorrection(CorrectionTarget Target,Guid RequestAuditId,Guid CommandId);
public sealed record VerifiedCorrectionEvidence(CorrectionBaseline Baseline,long CorrectedAmountRial,Guid EvidenceId,
    Guid CommandId,string ActorSubject,string EvidenceRef);
public sealed record FinancialCorrectionRequestRecord(CorrectionBaseline Baseline,long CorrectedAmountRial,
    string Reason,Guid EvidenceId,string EvidenceRef);
public sealed record FinancialCorrectionApprovalRecord(Guid RequestAuditId,FinancialCorrectionRequestRecord Request,string EvidenceRef);
public sealed record FinancialCorrectionResult(string Code,Guid? AuditId=null);

// Trusted admission must independently validate the authoritative evidence and
// exact proposed correction. A changed accounting value is not a refund,
// repayment, new receipt, or authority to execute a bank transaction.
public interface IDirectCorrectionAdmission
{
    Task<VerifiedCorrectionEvidence?> VerifyAsync(ClaimsPrincipal caller,CorrectionBaseline baseline,long correctedAmountRial,
        Guid evidenceId,Guid commandId,MoonDbContext db,CancellationToken ct);
}

public sealed class DirectFinancialCorrection(MoonDbContext db,IDirectCorrectionAdmission admission)
{
    public const string Receipt="RECEIPT";
    public const string Payout="PAYOUT";
    public const string RequestAction="finance.correction.requested";
    public const string ApprovalAction="finance.correction.approved";

    public async Task<FinancialCorrectionResult> RequestAsync(ClaimsPrincipal caller,RequestFinancialCorrection cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Target)||cmd.CommandId==Guid.Empty||cmd.EvidenceId==Guid.Empty||cmd.ExpectedAmountRial<=0
            ||cmd.CorrectedAmountRial<0||cmd.CorrectedAmountRial==cmd.ExpectedAmountRial
            ||string.IsNullOrWhiteSpace(cmd.Reason)||cmd.Reason.Length>4000)return new("invalid_correction_request");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(cmd.Target.OrganizationId),cmd.Target.OrganizationId,
            "finance.correction.request",ct);
        if(!auth.Allowed)return new("organization_correction_authority_required");
        await LockProject(cmd.Target.ProjectId,ct);
        var baseline=await ReadOriginalAsync(db,cmd.Target,ct);
        if(baseline is null||baseline.OriginalAmountRial!=cmd.ExpectedAmountRial)return new("correction_baseline_changed");
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="direct_financial_correction"
            &&x.SubjectId==Scope(cmd.Target)&&(x.Action==RequestAction||x.Action==ApprovalAction),ct))
            return new("correction_already_recorded");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,baseline,cmd.CorrectedAmountRial,cmd.EvidenceId,cmd.CommandId,db,ct);
        if(!Matches(proof,caller,baseline,cmd.CorrectedAmountRial,cmd.EvidenceId,cmd.CommandId))
            return new("correction_evidence_unverified");
        var value=new FinancialCorrectionRequestRecord(baseline,cmd.CorrectedAmountRial,cmd.Reason.Trim(),cmd.EvidenceId,proof!.EvidenceRef);
        var id=await Append(caller,cmd.Target,cmd.CommandId,RequestAction,value,ct);
        await tx.CommitAsync(ct);
        return new("requested",id);
    }

    public async Task<FinancialCorrectionResult> ApproveAsync(ClaimsPrincipal caller,ApproveFinancialCorrection cmd,CancellationToken ct=default)
    {
        if(!Valid(cmd.Target)||cmd.CommandId==Guid.Empty||cmd.RequestAuditId==Guid.Empty)return new("invalid_correction_approval");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,"finance.correction.approve",ct);
        if(!auth.Allowed)return new("moon_correction_authority_required");
        await LockProject(cmd.Target.ProjectId,ct);
        var scope=Scope(cmd.Target);
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="direct_financial_correction"
            &&x.SubjectId==scope&&(x.Action==RequestAction||x.Action==ApprovalAction)).ToListAsync(ct);
        var requests=rows.Where(x=>x.Action==RequestAction).ToArray();
        if(requests.Length!=1||requests[0].Id!=cmd.RequestAuditId)return new("correction_request_changed");
        if(rows.Any(x=>x.Action==ApprovalAction))return new("correction_already_approved");
        var row=requests[0];
        if(row.OrganizationId!=cmd.Target.OrganizationId.ToString()||row.ProjectId!=cmd.Target.ProjectId.ToString()
            ||!Evidence(row.ActorSubject)||row.ActorSubject==caller.FindFirstValue("sub"))return new("independent_correction_review_required");
        FinancialCorrectionRequestRecord? request;
        try{request=JsonSerializer.Deserialize<FinancialCorrectionRequestRecord>(row.AfterJson??"null");}
        catch(JsonException){return new("correction_history_invalid");}
        var baseline=await ReadOriginalAsync(db,cmd.Target,ct);
        if(baseline is null||request is null||request.Baseline!=baseline||request.CorrectedAmountRial<0
            ||request.CorrectedAmountRial==baseline.OriginalAmountRial||request.EvidenceId==Guid.Empty
            ||string.IsNullOrWhiteSpace(request.Reason)||!Evidence(request.EvidenceRef))
            return new("correction_baseline_changed");
        if(await CommandExists(cmd.CommandId,ct))return new("command_already_recorded");
        var proof=await admission.VerifyAsync(caller,baseline,request.CorrectedAmountRial,request.EvidenceId,cmd.CommandId,db,ct);
        if(!Matches(proof,caller,baseline,request.CorrectedAmountRial,request.EvidenceId,cmd.CommandId))
            return new("correction_evidence_unverified");
        var approval=new FinancialCorrectionApprovalRecord(row.Id,request,proof!.EvidenceRef);
        var id=await Append(caller,cmd.Target,cmd.CommandId,ApprovalAction,approval,ct);
        await tx.CommitAsync(ct);
        return new("approved",id);
    }

    // Fail closed until a separately reviewed projection can apply corrections
    // to funding, offsets, refunds and settlement. Never use original amounts as
    // spendable balances after a discrepancy has been recorded.
    public static Task<bool> HasUnresolvedProjectionAsync(MoonDbContext db,Guid projectId,CancellationToken ct=default)=>
        db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId.ToString()
            &&(x.Action==RequestAction||x.Action==ApprovalAction),ct);

    internal static async Task<CorrectionBaseline?> ReadOriginalAsync(MoonDbContext db,CorrectionTarget target,CancellationToken ct)
    {
        var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==target.ProjectId,ct);
        if(association is null||association.RegisteredOrganizationId!=target.OrganizationId)return null;
        if(target.Kind==Receipt)
        {
            var receipt=await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==target.RecordId,ct);
            if(receipt is null||receipt.ProjectId!=target.ProjectId||receipt.OrganizationId!=target.OrganizationId
                ||receipt.AssociationId!=association.AssociationId||receipt.AmountRial<=0)return null;
            return new(target,receipt.AmountRial,Digest(receipt));
        }
        var row=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==target.RecordId
            &&x.Action==DirectExecutionPayments.PaymentAction&&x.SubjectType=="execution_bank_transaction",ct);
        if(row is null||row.ProjectId!=target.ProjectId.ToString()||row.OrganizationId!=target.OrganizationId.ToString())return null;
        try
        {
            var payout=JsonSerializer.Deserialize<RecordedExecutionPayment>(row.AfterJson??"null");
            if(payout is null||payout.Identity.ProjectId!=target.ProjectId||payout.Identity.OrganizationId!=target.OrganizationId
                ||payout.Identity.AssociationId!=association.AssociationId||payout.AmountRial<=0
                ||payout.TransactionFingerprint!=row.SubjectId)return null;
            return new(target,payout.AmountRial,Digest(new{row.Id,row.ActorSubject,row.SubjectId,row.AfterJson,row.OccurredAtUtc}));
        }
        catch(JsonException){return null;}
    }
    private static string Digest<T>(T value)=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    internal static string Scope(CorrectionTarget t)=>t.Kind+":"+t.RecordId.ToString("D");
    internal static bool Valid(CorrectionTarget t)=>t.ProjectId!=Guid.Empty&&t.OrganizationId!=Guid.Empty&&t.RecordId!=Guid.Empty
        &&t.Kind is Receipt or Payout;
    internal static bool Evidence(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=200;
    private static bool Matches(VerifiedCorrectionEvidence? p,ClaimsPrincipal caller,CorrectionBaseline baseline,long amount,Guid evidence,Guid cmd)=>
        p is not null&&p.Baseline==baseline&&p.CorrectedAmountRial==amount&&p.EvidenceId==evidence&&p.CommandId==cmd
        &&p.ActorSubject==caller.FindFirstValue("sub")&&Evidence(p.EvidenceRef);
    private Task<int> LockProject(Guid id,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id} FOR UPDATE",ct);
    private Task<bool> CommandExists(Guid id,CancellationToken ct)=>db.AuditEvents.AsNoTracking().AnyAsync(x=>x.CorrelationId==id.ToString("D"),ct);
    private Task<Guid> Append<T>(ClaimsPrincipal caller,CorrectionTarget target,Guid cmd,string action,T value,CancellationToken ct)=>
        new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!,action,"direct_financial_correction",
            Scope(target),cmd.ToString("D"),OrganizationId:target.OrganizationId.ToString(),ProjectId:target.ProjectId.ToString(),
            AfterJson:JsonSerializer.Serialize(value)),ct);
}
