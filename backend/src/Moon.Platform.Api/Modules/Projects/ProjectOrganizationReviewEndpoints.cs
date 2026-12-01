using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProjectOrganizationCandidate(Guid OrganizationId, string Name);
public sealed record LegacyParticipationEvidence(bool HasCommitments, bool HasPaymentRecords,
    bool HasVerifiedStateOrTimestamp, bool HasReconciledStateOrTimestamp);
public sealed record RecordedReceivingOrganization(Guid AssociationId, Guid RegisteredOrganizationId, int ReviewedVersionNumber);
public sealed record OrganizationReviewVersion(Guid VersionId, int VersionNumber, bool IsLocked);
public sealed record ProjectOrganizationReviewView(Guid ProjectId, Guid StartupOrganizationId, string ProjectStatus,
    IReadOnlyList<ProjectOrganizationCandidate> Candidates, LegacyParticipationEvidence LegacyEvidence,
    bool AssignmentEnabled, RecordedReceivingOrganization? RecordedAssociation = null,
    OrganizationReviewVersion? CurrentVersion = null, IReadOnlyList<string>? AssignmentBlockers = null,
    SubmittedPlanReview? SubmittedPlan = null, ProjectDecisionAdmission? DecisionAdmission = null,
    AinehDecisionActions? Actions = null);
public sealed record AinehDecisionActions(bool CanApprove, bool CanReject);
public sealed record AinehProjectDecisionInput(Guid VersionId, string PlanDigest, string Decision,
    Guid? ReceivingOrganizationId, string? RejectionReason, Guid CommandId);

public sealed record ProjectDecisionAdmission(bool ApprovalEnabled, bool PublicationEnabled,
    bool AssociationMatchesVersion, IReadOnlyList<string> Blockers);

public static class ProjectOrganizationReviewEndpoints
{
    public static void MapProjectOrganizationReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/creative-house/project-organization-review/{projectId:guid}", ReadAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapPost("/api/v1/creative-house/project-organization-review/{projectId:guid}/decision", RecordDecisionAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapGet("/api/v1/creative-house/project-access", AinehProjectAccessEndpoints.ReadAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/evaluation-history", AinehEvaluationHistoryEndpoints.ListAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapGet("/api/v1/creative-house/dashboard", AinehDashboardEndpoints.ReadAsync)
            .RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-review-queue", AinehProjectReviewQueueEndpoints.ListAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
    }

    internal static async Task<bool> HasAinehMembershipAsync(MoonDbContext db, string subject, CancellationToken ct)
    {
        return await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join house in db.Organizations.AsNoTracking() on membership.OrganizationId equals house.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && house.Type == "creative_house" && house.Status == "active"
                && role.Id == SystemRoles.ProductOwnerId && role.Code == SystemRoles.ProductOwner
            select membership.Id).AnyAsync(ct);
    }

    public static async Task<IResult> RecordDecisionAsync(Guid projectId, AinehProjectDecisionInput input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || !caller.HasClaim("roles", SystemRoles.ProductOwner)
            || string.IsNullOrWhiteSpace(subject) || !await HasAinehMembershipAsync(db, subject, ct))
            return Results.Forbid();
        if (input.RejectionReason?.Length > 4000)
            return Results.BadRequest(new { code = "rejection_reason_too_long" });

        var admission = Admission(context);
        if (admission is null)
            return Results.Json(new { code = "decision_evidence_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        var result = await new InitialProjectDecisionCommands(db, admission).ExecuteAsync(caller, new(
            projectId, input.VersionId, input.PlanDigest, input.Decision, input.ReceivingOrganizationId,
            input.RejectionReason?.Trim(), input.CommandId), ct);
        return result.Code switch
        {
            "applied" => Results.Ok(result),
            "aineh_authority_required" => Results.Forbid(),
            "project_not_found" => Results.NotFound(result),
            "invalid_decision_command" or "receiving_organization_required" or "rejection_reason_required" => Results.BadRequest(result),
            _ => Results.Conflict(result),
        };
    }

    private static IInitialProjectDecisionAdmission? Admission(HttpContext context)
    {
        var providers = context.RequestServices?.GetServices<IInitialProjectDecisionAdmission>().Take(2).ToArray();
        return providers is { Length: 1 } ? providers[0] : null;
    }

    public static async Task<IResult> ReadAsync(Guid projectId, ClaimsPrincipal principal, HttpContext http,
        MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.ProductOwner))
            return Results.Forbid();

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        // Existing product_owner claim plus current persisted creative-house membership.
        // No evaluator, startup, organization or system-admin override.
        var authorized = await HasAinehMembershipAsync(db, subject, ct);
        if (!authorized) return Results.Forbid();

        // The existing Project.OrganizationId identifies the project-owning startup.
        // Do not reinterpret it as the funding-receiving organization.
        var project = await (
            from p in db.Projects.AsNoTracking()
            join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
            where p.Id == projectId && owner.Type == "startup"
            select new { p.Id, p.OrganizationId, p.Status, p.CurrentVersionNumber, p.SubmittedAtUtc }).SingleOrDefaultAsync(ct);
        if (project is null) return Results.NotFound();

        var versionRow = await db.ProjectVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.VersionNumber == project.CurrentVersionNumber, ct);
        var version = versionRow is null ? null :
            new OrganizationReviewVersion(versionRow.Id, versionRow.VersionNumber, versionRow.IsLocked && versionRow.LockedAtUtc != null);
        var submittedPlan = versionRow is not null && version is { IsLocked: true }
            && project.Status == ProjectStatuses.Submitted && project.SubmittedAtUtc != null
            ? CompleteProjectPlan.BuildReview(versionRow) : null;
        var candidates = await db.Organizations.AsNoTracking()
            .Where(x => x.Status == "active" && (x.Type == "supervisor" || x.Type == "emdad"))
            .OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new ProjectOrganizationCandidate(x.Id, x.Name)).ToListAsync(ct);
        var commitments = db.FundingCommitments.AsNoTracking().Where(x => x.ProjectId == projectId);
        var payments = from p in db.FundingPayments.AsNoTracking()
                       join c in commitments on p.CommitmentId equals c.Id
                       select p;
        var evidence = new LegacyParticipationEvidence(
            await commitments.AnyAsync(ct),
            await payments.AnyAsync(ct),
            await payments.AnyAsync(x => x.Status == PaymentStatuses.Verified || x.Status == PaymentStatuses.Reconciled
                || x.VerifiedAtUtc != null, ct),
            await commitments.AnyAsync(x => x.Status == CommitmentStatuses.Reconciled || x.ReconciledAtUtc != null, ct)
                || await payments.AnyAsync(x => x.Status == PaymentStatuses.Reconciled || x.ReconciledAtUtc != null, ct));
        var association = await db.ProjectReceivingOrganizations.AsNoTracking().Where(x => x.ProjectId == projectId)
            .Select(x => new RecordedReceivingOrganization(x.AssociationId, x.RegisteredOrganizationId, x.ReviewedVersionNumber))
            .SingleOrDefaultAsync(ct);
        // These are known missing contracts, not a computed eligibility decision.
        // No evidence assessment or principal designation is inferred from current roles.
        List<string> blockers = ["principal_authority_contract_pending", "assignment_transition_contract_pending",
            "historical_participation_assessment_pending"];
        if (version is null || !version.IsLocked || project.Status != ProjectStatuses.Submitted)
            blockers.Add("current_submitted_version_not_available");
        if (submittedPlan is not { StructurallyComplete: true })
            blockers.Add("complete_submitted_plan_not_available");
        if (association is not null)
            blockers.Add("existing_immutable_association");
        if (evidence.HasCommitments || evidence.HasPaymentRecords || evidence.HasVerifiedStateOrTimestamp || evidence.HasReconciledStateOrTimestamp)
            blockers.Add("legacy_financial_evidence_present");
        // Review readiness is not operational authorization. An old decision
        // or a selected recipient alone cannot admit the new approval flow.
        List<string> decisionBlockers = ["principal_authority_contract_pending", "project_decision_contract_pending",
            "historical_participation_assessment_pending", "assignment_transition_contract_pending"];
        if (submittedPlan is not { StructurallyComplete: true, PlanDigest: not null })
            decisionBlockers.Add("complete_submitted_plan_not_available");
        if (submittedPlan is { StructurallyComplete: true, PlanDigest: not null })
        {
            // Bind the displayed plan to the original submission audit, not merely a freshly computed hash.
            var projectKey = project.Id.ToString();
            var submissions = await db.AuditEvents.AsNoTracking()
                .Where(x => x.SubjectType == "project" && x.SubjectId == projectKey && x.Action == "project.submitted")
                .Take(2).ToListAsync(ct);
            var evidenceBlocker = ProjectSubmissionEvidence.Blocker(submissions, project.Id,
                project.OrganizationId, submittedPlan);
            if (evidenceBlocker is not null)
            {
                decisionBlockers.Add(evidenceBlocker);
                blockers.Add(evidenceBlocker);
            }
        }
        var associationMatches = version is not null && association?.ReviewedVersionNumber == version.VersionNumber;
        if (!associationMatches) decisionBlockers.Add("current_version_association_not_established");
        if (associationMatches && !candidates.Any(x => x.OrganizationId == association!.RegisteredOrganizationId))
            decisionBlockers.Add("recorded_recipient_not_active_candidate");
        var hasHistoricalDecision = await db.ProjectDecisions.AsNoTracking().AnyAsync(x => x.ProjectId == projectId, ct);
        if (hasHistoricalDecision)
            decisionBlockers.Add("historical_decision_requires_review");
        var decisionAdmission = new ProjectDecisionAdmission(false, false, associationMatches, decisionBlockers);

        AinehDecisionActions? actions = null;
        if (Admission(http) is not null && submittedPlan is { StructurallyComplete: true, PlanDigest: not null }
            && !blockers.Any(x => x.StartsWith("submission_audit_", StringComparison.Ordinal))
            && association is null && !hasHistoricalDecision && !evidence.HasCommitments && !evidence.HasPaymentRecords
            && !await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x => x.ProjectId == projectId, ct))
        {
            var authority = new ScopedCapabilityService(db);
            var canApprove = candidates.Count > 0 && await authority.AuthorizeAinehAsync(principal, "project.approve_assign", ct);
            var canReject = await authority.AuthorizeAinehAsync(principal, "project.reject", ct);
            if (canApprove || canReject) actions = new(canApprove, canReject);
        }
        await tx.CommitAsync(ct);
        // This is observed historical evidence, not a lock decision, assignment
        // permission, official account verification, or proof of absence of money.
        return Results.Ok(new ProjectOrganizationReviewView(project.Id, project.OrganizationId, project.Status,
            candidates, evidence, AssignmentEnabled: false, RecordedAssociation: association, CurrentVersion: version, AssignmentBlockers: blockers, SubmittedPlan: submittedPlan, DecisionAdmission: decisionAdmission, Actions: actions));
    }
}
