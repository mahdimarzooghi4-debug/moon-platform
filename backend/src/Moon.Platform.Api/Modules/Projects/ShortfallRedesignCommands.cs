using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record SubmitShortfallPlan(Guid ProjectId,Guid ClosureAuditId,int ExpectedRevision,Guid CommandId,
    string Title,string Description,string ProposalJson);
public sealed record ReviewShortfallPlan(Guid ProjectId,Guid ClosureAuditId,Guid VersionId,string PlanDigest,
    int ExpectedRevision,Guid CommandId,bool Approve,string? Reason);
public sealed record ShortfallPlanEvent(int Revision,string Kind,Guid ClosureAuditId,Guid OriginalVersionId,
    Guid VersionId,string PlanDigest,Guid AssociationId,Guid ReceivingOrganizationId,long BudgetRial,string ActorSubject,
    string? Reason);
public sealed record ShortfallPlanState(string Code,int Revision=0,ShortfallPlanEvent? Last=null,Guid? AuditId=null);

/// <summary>
/// Pre-execution shortfall exception only. Store the revised plan in the existing
/// immutable ProjectVersion history. Keep the original published pointer and
/// financial association: they are the baseline for actual receipts. Execution
/// consumes the separately approved version; no new fundraising is opened.
/// </summary>
public sealed class ShortfallRedesignCommands(MoonDbContext db)
{
    public const string Action="project.shortfall_plan.recorded";
    public const string Submitted="SUBMITTED";
    public const string Approved="APPROVED";
    public const string Rejected="REJECTED";

    public async Task<ShortfallPlanState> SubmitAsync(ClaimsPrincipal caller,SubmitShortfallPlan cmd,CancellationToken ct=default)
    {
        if(cmd.ProjectId==Guid.Empty||cmd.ClosureAuditId==Guid.Empty||cmd.CommandId==Guid.Empty||cmd.ExpectedRevision<0
            ||string.IsNullOrWhiteSpace(cmd.Title)||cmd.Title.Length>200||cmd.Description is null||cmd.Description.Length>8000
            ||string.IsNullOrWhiteSpace(cmd.ProposalJson))return new("invalid_redesign");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller,cmd.ProjectId,ct))
            return new("startup_authority_required");
        var closure=await EligibleAsync(cmd.ProjectId,cmd.ClosureAuditId,ct);
        if(closure is null)return new("shortfall_closure_required");
        var state=await ReadAsync(db,cmd.ProjectId,ct);
        if(state.Code!="ok")return state;
        if(state.Revision!=cmd.ExpectedRevision)return new("redesign_revision_changed");
        if(state.Last is not null&&state.Last.Kind!=Rejected)return new("redesign_already_submitted");
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.CorrelationId==cmd.CommandId.ToString("D"),ct))
            return new("command_already_recorded");
        var max=await db.ProjectVersions.AsNoTracking().Where(v=>v.ProjectId==cmd.ProjectId).MaxAsync(v=>v.VersionNumber,ct);
        var version=new ProjectVersion{ProjectId=cmd.ProjectId,VersionNumber=checked(max+1),Title=cmd.Title.Trim(),
            Description=cmd.Description,ProposalDataJson=cmd.ProposalJson,FundingTargetMinor=closure.ReceivedRial,
            FundingTargetCurrency="IRR",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow,CreatedBySubject=caller.FindFirstValue("sub")!};
        if(CompleteProjectPlan.ValidateForSubmission(version) is not null)
            return new("redesign_plan_incomplete_or_budget_mismatch");
        var plan=CompleteProjectPlan.BuildReview(version);
        if(!plan.StructurallyComplete||!plan.StageEvidenceRequirementsComplete||plan.PlanDigest is null)
            return new("redesign_plan_incomplete_or_budget_mismatch");
        db.ProjectVersions.Add(version);
        await db.SaveChangesAsync(ct);
        await db.Entry(version).ReloadAsync(ct);
        var digest=ProjectPlanFingerprint.Compute(version);
        var next=new ShortfallPlanEvent(checked(state.Revision+1),Submitted,cmd.ClosureAuditId,closure.VersionId,
            version.Id,digest,closure.AssociationId,closure.OrganizationId,closure.ReceivedRial,version.CreatedBySubject,null);
        var id=await AppendAsync(cmd.ProjectId,cmd.CommandId,next,ct);
        await tx.CommitAsync(ct);
        return new("applied",next.Revision,next,id);
    }

    public async Task<ShortfallPlanState> ReviewAsync(ClaimsPrincipal caller,ReviewShortfallPlan cmd,CancellationToken ct=default)
    {
        if(cmd.ProjectId==Guid.Empty||cmd.ClosureAuditId==Guid.Empty||cmd.VersionId==Guid.Empty||cmd.CommandId==Guid.Empty
            ||cmd.ExpectedRevision<=0||cmd.PlanDigest is not {Length:64}
            ||(cmd.Approve?cmd.Reason is not null:string.IsNullOrWhiteSpace(cmd.Reason)||cmd.Reason.Length>4000))
            return new("invalid_redesign_review");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,"project.revise",ct))
            return new("aineh_authority_required");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={cmd.ProjectId} FOR UPDATE",ct);
        var closure=await EligibleAsync(cmd.ProjectId,cmd.ClosureAuditId,ct);
        if(closure is null)return new("shortfall_closure_required");
        var state=await ReadAsync(db,cmd.ProjectId,ct);
        if(state.Code!="ok")return state;
        if(state.Revision!=cmd.ExpectedRevision)return new("redesign_revision_changed");
        var last=state.Last;
        if(last is null||last.Kind!=Submitted||last.VersionId!=cmd.VersionId||last.PlanDigest!=cmd.PlanDigest
            ||last.ClosureAuditId!=cmd.ClosureAuditId||last.BudgetRial!=closure.ReceivedRial)
            return new("redesign_baseline_changed");
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.CorrelationId==cmd.CommandId.ToString("D"),ct))
            return new("command_already_recorded");
        var next=last with{Revision=checked(last.Revision+1),Kind=cmd.Approve?Approved:Rejected,
            ActorSubject=caller.FindFirstValue("sub")!,Reason=cmd.Reason};
        var id=await AppendAsync(cmd.ProjectId,cmd.CommandId,next,ct);
        await tx.CommitAsync(ct);
        return new("applied",next.Revision,next,id);
    }

    private async Task<DirectFundingClosureRecord?> EligibleAsync(Guid projectId,Guid closureId,CancellationToken ct)
    {
        var key=projectId.ToString();
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.SubjectType=="project"&&a.SubjectId==key&&
            (a.Action=="execution.start.authorized"||a.Action=="execution.project.stopped"||a.Action=="execution.operational_closed"),ct)
            ||await db.Set<ExecutionStage>().AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct))return null;
        var closure=await DirectFundingClosure.ReadCurrentAsync(db,projectId,ct);
        return closure.Code=="already_closed"&&closure.AuditId==closureId&&closure.Closure?.Outcome==DirectFundingClosure.Shortfall
            &&closure.Closure.ReceivedRial>0?closure.Closure:null;
    }

    private Task<Guid> AppendAsync(Guid projectId,Guid commandId,ShortfallPlanEvent next,CancellationToken ct)=>
        new AuditWriter(db).AppendAsync(new AuditWriteRequest(next.ActorSubject,Action,"project",projectId.ToString(),
            commandId.ToString("D"),OrganizationId:next.ReceivingOrganizationId.ToString(),ProjectId:projectId.ToString(),
            AfterJson:JsonSerializer.Serialize(next)),ct);

    // All readers of the revised baseline use this replay, never the latest
    // version number. Historical approval is distinct from current funding.
    public static async Task<ShortfallPlanState> ReadAsync(MoonDbContext db,Guid projectId,CancellationToken ct=default)
    {
        if(db.Database.CurrentTransaction is null)return new("transaction_required");
        var key=projectId.ToString();
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="project"&&a.SubjectId==key&&a.Action==Action).ToListAsync(ct);
        if(rows.Count==0)return new("ok");
        var parsed=new List<(AuditEvent Audit,ShortfallPlanEvent Event)>();
        try
        {
            foreach(var row in rows)
            {
                var e=JsonSerializer.Deserialize<ShortfallPlanEvent>(row.AfterJson??"null");
                if(e is null||row.ActorSubject!=e.ActorSubject||row.ProjectId!=key
                    ||row.OrganizationId!=e.ReceivingOrganizationId.ToString()||string.IsNullOrWhiteSpace(e.ActorSubject)
                    ||!Guid.TryParse(row.CorrelationId,out var cid)||cid==Guid.Empty)return new("redesign_history_invalid");
                parsed.Add((row,e));
            }
            var first=parsed.OrderBy(x=>x.Event.Revision).First().Event;
            var closureRow=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==first.ClosureAuditId
                &&a.Action==DirectFundingClosure.Action&&a.ActorSubject==DirectFundingClosure.Actor&&a.ProjectId==key,ct);
            var closure=closureRow is null?null:JsonSerializer.Deserialize<DirectFundingClosureRecord>(closureRow.AfterJson??"null");
            var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(a=>a.ProjectId==projectId,ct);
            if(closure is null||closure.ProjectId!=projectId||closure.Outcome!=DirectFundingClosure.Shortfall
                ||closure.ReceivedRial<=0||closure.ReceivedRial>=closure.TargetRial||association is null
                ||association.AssociationId!=closure.AssociationId||association.RegisteredOrganizationId!=closure.OrganizationId)
                return new("redesign_history_invalid");
            ShortfallPlanEvent? last=null;Guid? id=null;
            var used=new HashSet<Guid>();
            foreach(var item in parsed.OrderBy(x=>x.Event.Revision))
            {
                var e=item.Event;
                if(e.Revision!=(last?.Revision??0)+1||e.ClosureAuditId!=first.ClosureAuditId||e.OriginalVersionId!=closure.VersionId
                    ||e.AssociationId!=closure.AssociationId||e.ReceivingOrganizationId!=closure.OrganizationId||e.BudgetRial!=closure.ReceivedRial
                    ||e.VersionId==closure.VersionId)return new("redesign_history_invalid");
                if(e.Kind==Submitted)
                {
                    if((last is not null&&last.Kind!=Rejected)||e.Reason is not null||!used.Add(e.VersionId))return new("redesign_history_invalid");
                    var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==projectId&&v.Id==e.VersionId,ct);
                    if(version is null||!version.IsLocked||version.LockedAtUtc is null||version.CreatedBySubject!=e.ActorSubject
                        ||version.FundingTargetMinor!=e.BudgetRial||version.FundingTargetCurrency!="IRR"
                        ||!CompleteProjectPlan.BuildReview(version).StructurallyComplete||ProjectPlanFingerprint.Compute(version)!=e.PlanDigest)
                        return new("redesign_history_invalid");
                }
                else if(last is null||last.Kind!=Submitted||e.VersionId!=last.VersionId||e.PlanDigest!=last.PlanDigest
                    ||(e.Kind==Approved?e.Reason is not null:e.Kind!=Rejected||string.IsNullOrWhiteSpace(e.Reason)))
                    return new("redesign_history_invalid");
                last=e;id=item.Audit.Id;
            }
            return new("ok",last!.Revision,last,id);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or OverflowException)
        {return new("redesign_history_invalid");}
    }
}
