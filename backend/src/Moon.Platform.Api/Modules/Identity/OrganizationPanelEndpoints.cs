using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record OrganizationPanelContext(Guid OrganizationId, string Name);
public sealed record OrganizationPanelProject(Guid ProjectId, string Title, string Status, int VersionNumber,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? ApprovedAtUtc, DateTimeOffset? PublishedAtUtc);
public sealed record OrganizationPanelProjectFinanceEntry(DateTimeOffset OccurredAtUtc, long AmountMinor,
    string Currency, string Kind, string Status, int? StageNumber, string? ContributorType);
public sealed record OrganizationPanelProjectDetails(OrganizationPanelProject Project,
    IReadOnlyList<OrganizationPanelProjectFinanceEntry> FinanceEntries);
public sealed record OrganizationPanelReleaseRequest(string ProjectTitle, int StageNumber, string StageTitle,
    string PerformanceSummary, DateTimeOffset ApprovedAtUtc, long? StageLimitMinor, string? Currency);
public sealed record OrganizationPanelTransaction(DateTimeOffset OccurredAtUtc, string ProjectTitle,
    long AmountMinor, string Currency, string Kind, string Status, int? StageNumber, string? ContributorType);

public static class OrganizationPanelEndpoints
{
    public static void MapOrganizationPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/contexts", ListAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects", ListProjectsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects/{projectId:guid}", GetProjectAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/release-requests", ListReleaseRequestsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/transactions", ListTransactionsAsync).RequireAuthorization();
    }

    public static async Task<IResult> ListAsync(ClaimsPrincipal principal, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasSupervisorRole(principal)) return Results.Forbid();

        var subject = principal.FindFirstValue("sub")!;
        var contexts = await ActiveOrganizations(db, subject)
            .OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new OrganizationPanelContext(x.Id, x.Name))
            .ToListAsync(ct);
        return contexts.Count == 0 ? Results.Forbid() : Results.Ok(contexts);
    }

    public static async Task<IResult> ListProjectsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !await HasActiveOrganizationAccessAsync(db, principal, subject, organizationId, ct))
            return Results.Forbid();

        var projects = await ApprovedProjectsFor(db, organizationId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenBy(x => x.ProjectId)
            .ToListAsync(ct);
        return Results.Ok(projects);
    }

    public static async Task<IResult> GetProjectAsync(Guid organizationId, Guid projectId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !await HasActiveOrganizationAccessAsync(db, principal, subject, organizationId, ct))
            return Results.Forbid();

        var project = await ApprovedProjectsFor(db, organizationId)
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (project is null) return Results.NotFound();

        var journals = await db.LedgerJournals.AsNoTracking()
            .Where(x => x.ProjectId == projectId
                && (x.Kind == LedgerJournalKinds.PaymentReconciliation || x.Kind == LedgerJournalKinds.StageDisbursement))
            .Select(x => new
            {
                x.Id,
                x.PaymentId,
                x.Kind,
                x.Currency,
                x.CreatedAtUtc,
                x.ExecutionDisbursementId,
                AmountMinor = db.LedgerEntries.AsNoTracking()
                    .Where(entry => entry.JournalId == x.Id)
                    .Select(entry => (long?)entry.AmountMinor)
                    .Max() ?? 0
            })
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        var paymentIds = journals.Where(x => x.PaymentId.HasValue).Select(x => x.PaymentId!.Value).ToArray();
        var contributorTypes = await (
            from payment in db.FundingPayments.AsNoTracking()
            join commitment in db.FundingCommitments.AsNoTracking() on payment.CommitmentId equals commitment.Id
            where paymentIds.Contains(payment.Id)
            select new { payment.Id, commitment.ContributorType })
            .ToDictionaryAsync(x => x.Id, x => x.ContributorType, ct);

        var reversedJournalIds = await db.LedgerJournals.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.Kind == LedgerJournalKinds.Reversal && x.ReversesJournalId != null)
            .Select(x => x.ReversesJournalId!.Value)
            .ToHashSetAsync(ct);
        var disbursementIds = journals.Where(x => x.ExecutionDisbursementId.HasValue)
            .Select(x => x.ExecutionDisbursementId!.Value).ToArray();
        var stageNumbers = await db.Set<ExecutionDisbursement>().AsNoTracking()
            .Where(x => disbursementIds.Contains(x.Id))
            .Join(db.Set<ExecutionStage>().AsNoTracking(), disbursement => disbursement.StageId,
                stage => stage.Id, (disbursement, stage) => new { disbursement.Id, stage.SequenceNumber })
            .ToDictionaryAsync(x => x.Id, x => x.SequenceNumber, ct);

        var financeEntries = journals.Select(x => new OrganizationPanelProjectFinanceEntry(
            x.CreatedAtUtc,
            x.AmountMinor,
            x.Currency,
            x.Kind == LedgerJournalKinds.PaymentReconciliation ? "receipt" : "stage_release",
            reversedJournalIds.Contains(x.Id) ? "reversed" : "posted",
            x.ExecutionDisbursementId is { } disbursementId && stageNumbers.TryGetValue(disbursementId, out var stageNumber)
                ? stageNumber : null,
            x.PaymentId is { } paymentId && contributorTypes.TryGetValue(paymentId, out var contributorType)
                ? contributorType : null)).ToArray();

        return Results.Ok(new OrganizationPanelProjectDetails(project, financeEntries));
    }

    public static async Task<IResult> ListReleaseRequestsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !await HasActiveOrganizationAccessAsync(db, principal, subject, organizationId, ct))
            return Results.Forbid();

        // A release candidate requires an active receiving-organization assignment,
        // a locked/current Aineh-approved project version, and an approved stage report.
        // This is a read-only review queue; it does not initiate a bank transfer.
        var projects = await ApprovedProjectsFor(db, organizationId)
            .Select(x => new { x.ProjectId, x.Title })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Title, ct);
        if (projects.Count == 0) return Results.Ok(Array.Empty<OrganizationPanelReleaseRequest>());
        var projectIds = projects.Keys.ToArray();

        var approvedStages = await (
            from report in db.Set<ProgressReport>().AsNoTracking()
            join stage in db.Set<ExecutionStage>().AsNoTracking() on report.StageId equals stage.Id
            where projectIds.Contains(report.ProjectId)
                && report.ProjectId == stage.ProjectId
                && report.Status == ProgressReportStatuses.Approved
                && report.ReviewedAtUtc != null
                && stage.Status == ExecutionStageStatuses.Completed
                && stage.CompletedAtUtc != null
            orderby report.ReviewedAtUtc descending, stage.SequenceNumber
            select new
            {
                report.ProjectId,
                StageNumber = stage.SequenceNumber,
                StageTitle = stage.Title,
                PerformanceSummary = report.Summary,
                ApprovedAtUtc = report.ReviewedAtUtc!.Value,
                stage.DisbursementLimitMinor,
                stage.DisbursementCurrency
            })
            .ToListAsync(ct);

        var requests = approvedStages.Select(x => new OrganizationPanelReleaseRequest(
            projects[x.ProjectId], x.StageNumber, x.StageTitle, x.PerformanceSummary,
            x.ApprovedAtUtc, x.DisbursementLimitMinor, x.DisbursementCurrency)).ToArray();
        return Results.Ok(requests);
    }

    public static async Task<IResult> ListTransactionsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !await HasActiveOrganizationAccessAsync(db, principal, subject, organizationId, ct))
            return Results.Forbid();

        var projects = await ApprovedProjectsFor(db, organizationId)
            .Select(x => new { x.ProjectId, x.Title })
            .ToDictionaryAsync(x => x.ProjectId, x => x.Title, ct);
        if (projects.Count == 0) return Results.Ok(Array.Empty<OrganizationPanelTransaction>());
        var projectIds = projects.Keys.ToArray();

        var journals = await db.LedgerJournals.AsNoTracking()
            .Where(x => projectIds.Contains(x.ProjectId)
                && (x.Kind == LedgerJournalKinds.PaymentReconciliation || x.Kind == LedgerJournalKinds.StageDisbursement))
            .Select(x => new
            {
                x.Id,
                x.ProjectId,
                x.PaymentId,
                x.Kind,
                x.Currency,
                x.CreatedAtUtc,
                x.ExecutionDisbursementId,
                AmountMinor = db.LedgerEntries.AsNoTracking()
                    .Where(entry => entry.JournalId == x.Id)
                    .Select(entry => (long?)entry.AmountMinor)
                    .Max() ?? 0
            })
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        var paymentIds = journals.Where(x => x.PaymentId.HasValue).Select(x => x.PaymentId!.Value).ToArray();
        var contributorTypes = await (
            from payment in db.FundingPayments.AsNoTracking()
            join commitment in db.FundingCommitments.AsNoTracking() on payment.CommitmentId equals commitment.Id
            where paymentIds.Contains(payment.Id)
            select new { payment.Id, commitment.ContributorType })
            .ToDictionaryAsync(x => x.Id, x => x.ContributorType, ct);

        var reversedJournalIds = await db.LedgerJournals.AsNoTracking()
            .Where(x => projectIds.Contains(x.ProjectId)
                && x.Kind == LedgerJournalKinds.Reversal && x.ReversesJournalId != null)
            .Select(x => x.ReversesJournalId!.Value)
            .ToHashSetAsync(ct);
        var disbursementIds = journals.Where(x => x.ExecutionDisbursementId.HasValue)
            .Select(x => x.ExecutionDisbursementId!.Value).ToArray();
        var stageNumbers = await db.Set<ExecutionDisbursement>().AsNoTracking()
            .Where(x => disbursementIds.Contains(x.Id))
            .Join(db.Set<ExecutionStage>().AsNoTracking(), disbursement => disbursement.StageId,
                stage => stage.Id, (disbursement, stage) => new { disbursement.Id, stage.SequenceNumber })
            .ToDictionaryAsync(x => x.Id, x => x.SequenceNumber, ct);

        var transactions = journals.Select(x => new OrganizationPanelTransaction(
            x.CreatedAtUtc,
            projects[x.ProjectId],
            x.AmountMinor,
            x.Currency,
            x.Kind == LedgerJournalKinds.PaymentReconciliation ? "receipt" : "ledger_release",
            reversedJournalIds.Contains(x.Id) ? "reversed" : "posted",
            x.ExecutionDisbursementId is { } disbursementId && stageNumbers.TryGetValue(disbursementId, out var stageNumber)
                ? stageNumber : null,
            x.PaymentId is { } paymentId && contributorTypes.TryGetValue(paymentId, out var contributorType)
                ? contributorType : null)).ToArray();

        return Results.Ok(transactions);
    }

    private static bool HasSupervisorRole(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(principal.FindFirstValue("sub"))
        && principal.HasClaim("roles", SystemRoles.Supervisor);

    private static IQueryable<Organization> ActiveOrganizations(MoonDbContext db, string subject) =>
        from user in db.Users.AsNoTracking()
        join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
        join organization in db.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
        join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
        where user.ExternalSubject == subject && user.IsActive && membership.IsActive
            && organization.Status == "active"
            && (organization.Type == "supervisor" || organization.Type == "emdad")
            && role.Id == SystemRoles.SupervisorId && role.Code == SystemRoles.Supervisor
        select organization;

    private static async Task<bool> HasActiveOrganizationAccessAsync(MoonDbContext db, ClaimsPrincipal principal,
        string subject, Guid organizationId, CancellationToken ct) =>
        HasSupervisorRole(principal) && await ActiveOrganizations(db, subject)
            .AnyAsync(x => x.Id == organizationId, ct);

    private static IQueryable<OrganizationPanelProject> ApprovedProjectsFor(MoonDbContext db, Guid organizationId)
    {
        // A receiving association alone is not enough: only surface the exact locked
        // version that has an Aineh approval and is still the project's current version.
        return from association in db.ProjectReceivingOrganizations.AsNoTracking()
            join project in db.Projects.AsNoTracking() on association.ProjectId equals project.Id
            join version in db.ProjectVersions.AsNoTracking() on project.Id equals version.ProjectId
            join decision in db.ProjectDecisions.AsNoTracking() on project.Id equals decision.ProjectId
            join evaluation in db.ProjectEvaluations.AsNoTracking() on decision.EvaluationId equals evaluation.Id
            where association.RegisteredOrganizationId == organizationId
                && association.ReviewedVersionNumber == project.CurrentVersionNumber
                && version.VersionNumber == project.CurrentVersionNumber
                && version.IsLocked && version.LockedAtUtc != null
                && (project.Status == ProjectStatuses.Approved || project.Status == ProjectStatuses.Published)
                && project.ApprovedAtUtc != null
                && decision.Outcome == ProjectDecisionOutcomes.Approve
                && evaluation.ProjectId == project.Id
                && evaluation.ProjectVersionId == version.Id
                && evaluation.Status == EvaluationStatuses.Completed
                && evaluation.HasConflict == false
                && evaluation.CompletedAtUtc != null
            select new OrganizationPanelProject(project.Id, version.Title, project.Status,
                project.CurrentVersionNumber, project.CreatedAtUtc, project.ApprovedAtUtc, project.PublishedAtUtc);
    }
}
