using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ProjectStartAuthorizationCommand(Guid ProjectId, Guid ExpectedVersionId,
    string ExpectedPlanDigest, Guid ExpectedAssociationId, DateOnly OfficialStartDate, Guid CommandId);
public sealed record ProjectStartProof(string ActorSubject, string FundingEvidenceRef,
    Guid VersionId, string PlanDigest, Guid AssociationId, Guid RegisteredOrganizationId,
    ExecutionStartFacts Funding, IReadOnlyList<RelativeStageTerm> ApprovedRelativeStages, Guid? FundingClosureAuditId = null);
public sealed record ProjectStartAuthorizationResult(string Code, Guid? AuthorizationAuditId = null);

// Trusted adapter must check Aineh operation authority within this transaction,
// hold the shared authority/funding locks in global order, and obtain the exact
// approved structured terms. No live adapter is registered. Never trust caller
// supplied funding facts, relative stage terms or a fabricated evidence reference.
public interface IProjectStartAdmission
{
    Task<ProjectStartProof?> VerifyAsync(ClaimsPrincipal caller, ProjectStartAuthorizationCommand command,
        MoonDbContext db, CancellationToken ct);
}

public sealed class ProjectStartAuthorizationCommands(MoonDbContext db, IProjectStartAdmission admission)
{
    public async Task<ProjectStartAuthorizationResult> ExecuteAsync(ClaimsPrincipal caller,
        ProjectStartAuthorizationCommand command, CancellationToken ct = default)
    {
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject) || subject.Length > 200
            || !caller.HasClaim("roles", SystemRoles.ProductOwner))
            return new("aineh_authority_required");
        if (command.ProjectId == Guid.Empty || command.ExpectedVersionId == Guid.Empty
            || command.ExpectedAssociationId == Guid.Empty || command.CommandId == Guid.Empty
            || command.OfficialStartDate == default || command.ExpectedPlanDigest is not { Length: 64 }
            || command.ExpectedPlanDigest.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
            return new("invalid_start_command");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if(!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,"project.start.authorize",ct))
            return new("aineh_authority_required");
        var proof = await admission.VerifyAsync(caller, command, db, ct);
        if (proof is null || proof.ActorSubject != subject || string.IsNullOrWhiteSpace(proof.FundingEvidenceRef)
            || proof.FundingEvidenceRef.Length > 200)
            return new("start_evidence_not_verified");
        if (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)
            || await db.Organizations.AsNoTracking().CountAsync(o => o.Type == "creative_house", ct) != 1)
            return new("aineh_authority_required");

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\" = {command.ProjectId} FOR UPDATE", ct);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.ProjectId, ct);
        if (project is null) return new("project_not_found");
        var projectKey = project.Id.ToString();
        // Published legacy status alone is not evidence of modern approval.
        if (project.Status != ProjectStatuses.Published || project.PublishedAtUtc is null)
            return new("publication_not_confirmed");
        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
            v.ProjectId == project.Id && v.VersionNumber == project.CurrentVersionNumber, ct);
        var originalVersion=version;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,project.Id,ct);
        if(redesign.Code!="ok")return new(redesign.Code);
        if(redesign.Last?.Kind==ShortfallRedesignCommands.Approved)
            version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==project.Id
                &&v.Id==redesign.Last.VersionId,ct);
        if (version is null || originalVersion is null || !version.IsLocked || version.LockedAtUtc is null
            || version.Id != command.ExpectedVersionId || proof.VersionId != version.Id)
            return new("project_version_changed");
        var plan = CompleteProjectPlan.BuildReview(version);
        if (!plan.StructurallyComplete || plan.PlanDigest != command.ExpectedPlanDigest
            || proof.PlanDigest != command.ExpectedPlanDigest)
            return new("approved_plan_changed");
        var association = await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(
            x => x.ProjectId == project.Id, ct);
        // Initial association foundation only. Reassignment/redesign require
        // a later current-association adapter, not a silent reinterpretation.
        if (association is null || association.AssociationId != command.ExpectedAssociationId
            || association.AssociationId != proof.AssociationId
            || association.RegisteredOrganizationId != proof.RegisteredOrganizationId
            || association.ReviewedVersionNumber != originalVersion.VersionNumber)
            return new("current_association_not_verified");
        if (!await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == association.RegisteredOrganizationId
            && o.Status == "active" && (o.Type == "supervisor" || o.Type == "emdad"), ct))
            return new("receiving_organization_inactive");
        if (version.FundingTargetCurrency != "IRR" || version.FundingTargetMinor != proof.Funding.ApprovedBudgetRial)
            return new("approved_budget_changed");

        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.SubjectType == "project" && x.SubjectId == projectKey
            && (x.Action == "execution.start.authorized" || x.Action == "execution.project.stopped"), ct))
            return new("start_or_stop_already_recorded");
        if (await db.Set<ExecutionStage>().AsNoTracking().AnyAsync(x => x.ProjectId == project.Id, ct))
            return new("legacy_execution_requires_review");
        var correlation = command.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.execution-start-command:" + correlation}, 0))", ct);
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.CorrelationId == correlation, ct))
            return new("command_already_recorded");
        var blocker = ExecutionStartBoundary.Blocker(proof.Funding);
        if (blocker is not null) return new(blocker);
        if (plan.Stages is null || proof.ApprovedRelativeStages is null
            || proof.ApprovedRelativeStages.Count != plan.Stages.Count)
            return new("approved_relative_stages_required");
        var approvedTerms = ApprovedExecutionSchedule.ReadApprovedTerms(plan.Stages);
        if (approvedTerms is null)
            return new("approved_relative_stages_unresolved");
        if (!approvedTerms.SequenceEqual(proof.ApprovedRelativeStages))
            return new("approved_relative_stages_changed");
        var closure=await DirectFundingClosure.ReadCurrentAsync(db,project.Id,ct);
        if(closure.Code!="already_closed"||closure.AuditId!=proof.FundingClosureAuditId||closure.Closure is null)
            return new("funding_closure_unverified");
        if(closure.Closure.Outcome==DirectFundingClosure.Shortfall)
        {
            if(redesign.Last?.Kind!=ShortfallRedesignCommands.Approved||redesign.Last.ClosureAuditId!=closure.AuditId
                ||redesign.Last.VersionId!=version.Id||redesign.Last.BudgetRial!=closure.Closure.ReceivedRial)
                return new("shortfall_redesign_approval_required");
        }
        else if(closure.Closure.Outcome!=DirectFundingClosure.Full||redesign.Last is not null)
            return new("funding_closure_unverified");
        if(closure.Closure.ReceivedRial!=proof.Funding.VerifiedReconciledRial
            ||closure.Closure.ReceivedRial!=proof.Funding.ApprovedBudgetRial)
            return new("funding_closure_amount_mismatch");
        IReadOnlyList<ScheduledStage> schedule;
        try { schedule = ApprovedExecutionSchedule.Build(command.OfficialStartDate, approvedTerms); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentOutOfRangeException)
        { return new("invalid_approved_relative_schedule"); }

        // Durable recorded authorization, not a legacy execution-stage mutation,
        // payment authorization or actual start telemetry. The subsequent stage
        // workflow must consume this exact immutable baseline.
        var auditId = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject,
            "execution.start.authorized", "project", projectKey, correlation,
            OrganizationId: project.OrganizationId.ToString(), ProjectId: projectKey,
            AfterJson: JsonSerializer.Serialize(new
            {
                VersionId = version.Id, PlanDigest = plan.PlanDigest, association.AssociationId,
                association.RegisteredOrganizationId, command.OfficialStartDate,
                proof.FundingEvidenceRef, proof.FundingClosureAuditId, RedesignApprovalAuditId=redesign.Last?.Kind==ShortfallRedesignCommands.Approved?redesign.AuditId:null, proof.Funding.ApprovedBudgetRial,
                proof.Funding.VerifiedReconciledRial, RelativeStages = approvedTerms, Schedule = schedule
            })), ct);
        await tx.CommitAsync(ct);
        return new("applied", auditId);
    }
}
