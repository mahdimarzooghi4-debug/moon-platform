using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record InitialProjectDecisionCommand(Guid ProjectId, Guid ExpectedVersionId, string ExpectedPlanDigest,
    string Decision, Guid? ReceivingOrganizationId, string? RejectionReason, Guid CommandId);

public sealed record InitialProjectDecisionResult(string Code, Guid? AssociationId = null, string? Status = null)
{
    public bool Succeeded => Code == "applied";
}

// Production implementation must authorize the exact scoped operation under the
// principal/delegation lock inside the caller's transaction. It must also verify
// that historical funding has been conclusively assessed (not just empty legacy tables).
// No runtime implementation or endpoint is registered in this slice.
public interface IInitialProjectDecisionAdmission
{
    Task<bool> AuthorizeAsync(ClaimsPrincipal caller, InitialProjectDecisionCommand command, MoonDbContext db, CancellationToken ct);
    Task<string?> ConfirmNoHistoricalParticipationAsync(Guid projectId, MoonDbContext db, CancellationToken ct);
}

public sealed class InitialProjectDecisionCommands(MoonDbContext db, IInitialProjectDecisionAdmission admission)
{
    public async Task<InitialProjectDecisionResult> ExecuteAsync(ClaimsPrincipal caller,
        InitialProjectDecisionCommand command, CancellationToken ct = default)
    {
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject) || subject.Length > 200
            || !caller.HasClaim("roles", SystemRoles.ProductOwner))
            return new("aineh_authority_required");
        if (command.ProjectId == Guid.Empty || command.ExpectedVersionId == Guid.Empty || command.CommandId == Guid.Empty
            || command.ExpectedPlanDigest is not { Length: 64 }
            || command.ExpectedPlanDigest.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            || command.Decision is not ("APPROVE" or "REJECT"))
            return new("invalid_decision_command");
        if (command.Decision == "APPROVE" && (command.ReceivingOrganizationId is null || command.ReceivingOrganizationId == Guid.Empty
            || !string.IsNullOrWhiteSpace(command.RejectionReason)))
            return new("receiving_organization_required");
        if (command.Decision == "REJECT" && (command.ReceivingOrganizationId is not null
            || string.IsNullOrWhiteSpace(command.RejectionReason)))
            return new("rejection_reason_required");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var operation=command.Decision=="APPROVE"?"project.approve_assign":"project.reject";
        if (!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,operation,ct)
            || !await admission.AuthorizeAsync(caller, command, db, ct)
            || !await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)
            || await db.Organizations.AsNoTracking().CountAsync(o => o.Type == "creative_house", ct) != 1)
            return new("aineh_authority_required");

        // Reuse the row-lock boundary of draft/version/submit commands.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\" = {command.ProjectId} FOR UPDATE", ct);
        var project = await db.Projects.SingleOrDefaultAsync(p => p.Id == command.ProjectId, ct);
        if (project is null) return new("project_not_found");
        await db.Entry(project).ReloadAsync(ct);
        if (project.Status != ProjectStatuses.Submitted || project.SubmittedAtUtc is null)
            return new("project_not_submitted");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\" = {project.OrganizationId} FOR UPDATE", ct);
        if (!await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == project.OrganizationId && o.Type == "startup" && o.Status == "active", ct))
            return new("startup_owner_not_active");

        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
            v.ProjectId == project.Id && v.VersionNumber == project.CurrentVersionNumber, ct);
        if (version is null || version.Id != command.ExpectedVersionId || !version.IsLocked || version.LockedAtUtc is null)
            return new("project_version_changed");
        var plan = CompleteProjectPlan.BuildReview(version);
        if (!plan.StructurallyComplete || plan.PlanDigest is null)
            return new("complete_submitted_plan_not_available");
        if (plan.PlanDigest != command.ExpectedPlanDigest)
            return new("project_plan_digest_changed");

        var projectKey = project.Id.ToString();
        var submissions = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == "project"
            && x.SubjectId == projectKey && x.Action == "project.submitted").Take(2).ToListAsync(ct);
        var blocker = ProjectSubmissionEvidence.Blocker(submissions, project.Id, project.OrganizationId, plan);
        if (blocker is not null) return new(blocker);
        var correlation = command.CommandId.ToString("D");
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.CorrelationId == correlation, ct))
            return new("command_already_recorded");
        if (await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(x => x.ProjectId == project.Id, ct)
            || await db.ProjectDecisions.AsNoTracking().AnyAsync(x => x.ProjectId == project.Id, ct)
            || await db.AuditEvents.AsNoTracking().AnyAsync(x => x.SubjectType == "project" && x.SubjectId == projectKey
                && (x.Action == "project.initial_approval" || x.Action == "project.initial_rejection"), ct))
            return new("historical_decision_requires_review");
        // Existing legacy evidence is never silently classified as absent or resolved.
        if (await db.FundingCommitments.AsNoTracking().AnyAsync(x => x.ProjectId == project.Id, ct))
            return new("legacy_financial_evidence_present");
        var financialEvidenceRef = await admission.ConfirmNoHistoricalParticipationAsync(project.Id, db, ct);
        if (string.IsNullOrWhiteSpace(financialEvidenceRef))
            return new("historical_participation_not_verified");

        var audit = new AuditWriter(db);
        Guid? associationId = null;
        var now = DateTimeOffset.UtcNow;
        if (command.Decision == "APPROVE")
        {
            var orgId = command.ReceivingOrganizationId!.Value;
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\" = {orgId} FOR UPDATE", ct);
            if (!await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == orgId && o.Status == "active"
                && (o.Type == "supervisor" || o.Type == "emdad"), ct))
                return new("receiving_organization_invalid");
            var association = new ProjectReceivingOrganization
            {
                ProjectId = project.Id, RegisteredOrganizationId = orgId, ReviewedVersionNumber = version.VersionNumber,
                SelectedBySubject = subject, CorrelationId = correlation, SelectedAtUtc = now
            };
            db.ProjectReceivingOrganizations.Add(association);
            associationId = association.AssociationId;
            project.Status = ProjectStatuses.Approved;
            project.ApprovedAtUtc = now;
        }
        else
        {
            project.Status = ProjectStatuses.Rejected;
        }
        await db.SaveChangesAsync(ct);
        await audit.AppendAsync(new AuditWriteRequest(subject, command.Decision == "APPROVE"
            ? "project.initial_approval" : "project.initial_rejection", "project", projectKey, correlation,
            OrganizationId: project.OrganizationId.ToString(), ProjectId: projectKey,
            BeforeJson: JsonSerializer.Serialize(new { Status = ProjectStatuses.Submitted }),
            AfterJson: JsonSerializer.Serialize(new
            {
                project.Status, VersionId = version.Id, version.VersionNumber, PlanDigest = plan.PlanDigest,
                AssociationId = associationId, command.ReceivingOrganizationId,
                RejectionReason = command.Decision == "REJECT" ? command.RejectionReason : null,
                FinancialEvidenceRef = financialEvidenceRef, SubmissionAuditId = submissions.Single().Id
            })), ct);
        if (associationId is not null)
        {
            // Durable publication intent only. Future CP-04 worker must consume
            // this exact approved version; no public site or funding activation here.
            await audit.AppendAsync(new AuditWriteRequest(subject, "project.publication_requested", "project", projectKey,
                correlation, OrganizationId: project.OrganizationId.ToString(), ProjectId: projectKey,
                AfterJson: JsonSerializer.Serialize(new { VersionId = version.Id, PlanDigest = plan.PlanDigest, AssociationId = associationId })), ct);
        }
        await tx.CommitAsync(ct);
        return new("applied", associationId, project.Status);
    }
}
