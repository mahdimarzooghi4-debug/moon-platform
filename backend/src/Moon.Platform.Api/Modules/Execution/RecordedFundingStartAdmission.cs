using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

// Derive start admission only from the actual immutable, revalidated closure
// and exact approved plan. This is not a bank evidence or payment adapter.
// The caller's transaction already holds the Moon/Aineh authority locks;
// the project lock serializes with receipt, reservation and closure commands.
public sealed class RecordedFundingStartAdmission : IProjectStartAdmission
{
    public async Task<ProjectStartProof?> VerifyAsync(ClaimsPrincipal caller, ProjectStartAuthorizationCommand command,
        MoonDbContext db, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null
            || !await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,"project.start.authorize",ct))
            return null;
        var subject=caller.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject)) return null;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={command.ProjectId} FOR UPDATE",ct);
        var recorded=await DirectFundingClosure.ReadCurrentAsync(db,command.ProjectId,ct);
        if (recorded.Code!="already_closed" || recorded.AuditId is not Guid closureId || recorded.Closure is not { } closure
            || closure.AssociationId!=command.ExpectedAssociationId || closure.ReceivedRial<=0
            || closure.Outcome is not (DirectFundingClosure.Full or DirectFundingClosure.Shortfall))
            return null;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,command.ProjectId,ct);
        if (redesign.Code!="ok") return null;
        var shortfall=closure.Outcome==DirectFundingClosure.Shortfall;
        Guid versionId;
        string digest;
        if (shortfall)
        {
            if (redesign.Last is not { Kind: ShortfallRedesignCommands.Approved } approved
                || redesign.AuditId is null || approved.ClosureAuditId!=closureId
                || approved.OriginalVersionId!=closure.VersionId || approved.AssociationId!=closure.AssociationId
                || approved.ReceivingOrganizationId!=closure.OrganizationId || approved.BudgetRial!=closure.ReceivedRial)
                return null;
            versionId=approved.VersionId;
            digest=approved.PlanDigest;
        }
        else
        {
            if (redesign.Last is not null || closure.ReceivedRial!=closure.TargetRial) return null;
            versionId=closure.VersionId;
            digest=closure.PlanDigest;
        }
        if (versionId!=command.ExpectedVersionId || digest!=command.ExpectedPlanDigest) return null;
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==command.ProjectId
            && v.Id==versionId,ct);
        if (version is null || !version.IsLocked || version.LockedAtUtc is null
            || version.FundingTargetCurrency!="IRR" || version.FundingTargetMinor!=closure.ReceivedRial)
            return null;
        var plan=CompleteProjectPlan.BuildReview(version);
        if (!plan.StructurallyComplete || plan.PlanDigest!=digest
            || ApprovedExecutionSchedule.ReadApprovedTerms(plan.Stages) is not { } terms) return null;
        // Every fact is derived from the validated closure or exact plan above.
        // No caller flags, synthetic receipt, transfer, or gateway operation.
        var facts=new ExecutionStartFacts(closure.ReceivedRial,closure.ReceivedRial,
            HistoryComplete:true,PublicationConfirmed:true,FundingClosed:true,PendingResolved:true,
            ShortfallRedesignRequired:shortfall,ShortfallRedesignApproved:shortfall,
            ExactApprovedPlan:true,ReceivingOrganizationLocked:true,ExcessResolved:true);
        return new(subject,closure.EvidenceRef,versionId,digest,closure.AssociationId,closure.OrganizationId,
            facts,terms,closureId);
    }
}
