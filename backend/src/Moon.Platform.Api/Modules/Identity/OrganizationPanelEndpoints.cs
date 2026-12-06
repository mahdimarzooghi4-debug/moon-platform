using Moon.Platform.Api.Common.Auditing;
using System.Data;
using System.Text.Json;
using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record UpdateOrganizationName(string Name, string ExpectedName);
public sealed record OrganizationPanelContext(Guid OrganizationId, string Name);
public sealed record OrganizationPanelProject(Guid ProjectId, string Title, string Status, int VersionNumber,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? ApprovedAtUtc, DateTimeOffset? PublishedAtUtc);
public sealed record OrganizationPanelProjectFinanceEntry(DateTimeOffset OccurredAtUtc, long AmountMinor,
    string Currency, string Kind, string Status, int? StageNumber, string? ContributorType);
public sealed record OrganizationPanelProjectDetails(OrganizationPanelProject Project,
    IReadOnlyList<OrganizationPanelProjectFinanceEntry> FinanceEntries, string Description, string StartupName,
    long? FundingTargetMinor, string? FundingCurrency, decimal? ReceivedMinor, decimal? PaidMinor,
    bool HasCoverImage, bool FinanceAvailable, bool CanRecordReceipt = false);

public sealed record OrganizationPanelReleaseRequest(Guid ReportId, Guid ProjectId, string ProjectTitle, int StageNumber, string StageTitle,
    string PerformanceSummary, DateTimeOffset ApprovedAtUtc, long? StageLimitMinor, string? Currency,
    DateTimeOffset? RequestedAtUtc = null, bool CanRecordPayment = false);
public sealed record OrganizationPanelTransaction(DateTimeOffset OccurredAtUtc, string ProjectTitle,
    long AmountMinor, string Currency, string Kind, string Status, int? StageNumber, string? ContributorType);

public static class OrganizationPanelEndpoints
{
    public static void MapOrganizationPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/contexts", ListAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/workspace/profile", UpdateProfileAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/workspace/projects", ListProjectsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/workspace/projects/{projectId:guid}", GetProjectAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/workspace/projects/{projectId:guid}/cover", GetProjectCoverAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/workspace/release-requests", ListReleaseRequestsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/workspace/transactions", ListTransactionsAsync).RequireAuthorization();
    }

    public static async Task<IResult> UpdateProfileAsync(Guid organizationId, UpdateOrganizationName input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var name = input.Name?.Trim();
        if (name is not { Length: > 0 and <= 200 } || name.Any(char.IsControl))
            return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var authority = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId,
            PrincipalCapabilityBoundary.ManageSubordinateAccess, ct);
        if (!authority.Allowed) return Results.Forbid();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.organizations WHERE \"Id\"={organizationId} FOR UPDATE",ct);
        var organization = await db.Organizations.SingleOrDefaultAsync(x => x.Id == organizationId && x.Status == "active",ct);
        if (organization is null) return Results.NotFound();
        if (organization.Name == name) return Results.Ok(new OrganizationPanelContext(organizationId,name));
        if (organization.Name != input.ExpectedName) return Results.Conflict();
        var prior = organization.Name;
        organization.Name = name;
        await db.SaveChangesAsync(ct);
        var scope = organizationId.ToString("D");
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!,
            "organization.profile_updated", "organization", scope, Guid.NewGuid().ToString("D"), OrganizationId: scope,
            BeforeJson: JsonSerializer.Serialize(new { Name = prior }),
            AfterJson: JsonSerializer.Serialize(new { Name = name })), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new OrganizationPanelContext(organizationId,name));
    }

    public static async Task<IResult> ListAsync(ClaimsPrincipal principal, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var contexts = await GetContextsAsync(principal, db, ct);
        return contexts.Count == 0 ? Results.Forbid() : Results.Ok(contexts);
    }

    public static async Task<IResult> ListProjectsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var contexts = await GetContextsAsync(principal, db, ct);
        if (!contexts.Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();

        var projects = await ApprovedProjectsFor(db, organizationId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenBy(x => x.ProjectId)
            .ToListAsync(ct);
        return Results.Ok(projects.Select(x => x.ToProject()));
    }

    public static async Task<IResult> GetProjectAsync(Guid organizationId, Guid projectId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contexts = await GetContextsAsync(principal, db, ct);
        if (!contexts.Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();

        var project = await ApprovedProjectsFor(db, organizationId)
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (project is null) return Results.NotFound();

        if (project.UsesDirectFunding)
        {
            var view = await DirectFinancialCorrectionProjection.ReadLockedAsync(db, projectId, organizationId, ct);
            if (view.Amounts is not { } amounts)
                return Results.Ok(project.ToDetails([], null, null, false));

            var entries = await ReadDirectEntriesAsync(db, organizationId, projectId, amounts, ct);
            var canRecord = project.Status == ProjectStatuses.Published
                && (await new ScopedCapabilityService(db).AuthorizeAsync(principal,
                    PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.receipt.verify", ct)).Allowed;
            await tx.CommitAsync(ct);
            return Results.Ok(project.ToDetails(entries, amounts.CorrectedReceiptsRial, amounts.CorrectedPayoutsRial, true)
                with { CanRecordReceipt = canRecord });
        }

        var journals = await db.LedgerJournals.AsNoTracking()
            .Where(x => x.ProjectId == projectId
                && (x.Kind == LedgerJournalKinds.PaymentReconciliation || x.Kind == LedgerJournalKinds.StageDisbursement))
            .Select(x => new
            {
                x.Id,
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
            null)).ToArray();

        var activeEntries = financeEntries.Where(x => x.Status == "posted" && x.Currency == project.FundingCurrency).ToArray();
        return Results.Ok(project.ToDetails(financeEntries,
            activeEntries.Where(x => x.Kind == "receipt").Sum(x => (decimal)x.AmountMinor),
            activeEntries.Where(x => x.Kind == "stage_release").Sum(x => (decimal)x.AmountMinor), true));
    }

    private static async Task<OrganizationPanelProjectFinanceEntry[]> ReadDirectEntriesAsync(MoonDbContext db,
        Guid organizationId, Guid projectId, CorrectedProjectAmounts amounts, CancellationToken ct)
    {
        var receipts = await db.DirectFundingReceipts.AsNoTracking().Where(x => x.ProjectId == projectId
            && x.OrganizationId == organizationId).ToListAsync(ct);
        var projectKey = projectId.ToString("D");
        var payouts = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey
            && x.Action == DirectExecutionPayments.PaymentAction).ToListAsync(ct);
        var corrections = amounts.Corrections.ToDictionary(x => x.Baseline.Target, x => x.CorrectedAmountRial);
        return receipts.Select(x => new OrganizationPanelProjectFinanceEntry(x.ReceivedAtUtc,
            corrections.GetValueOrDefault(new(projectId, organizationId, DirectFinancialCorrection.Receipt, x.Id), x.AmountRial),
            "IRR", "receipt", "posted", null, x.ContributorKind.ToLowerInvariant()))
            .Concat(payouts.Select(x =>
            {
                // The projection above verified these same records in this snapshot.
                var payment = JsonSerializer.Deserialize<RecordedExecutionPayment>(x.AfterJson!)!;
                return new OrganizationPanelProjectFinanceEntry(payment.PaidAtUtc,
                    corrections.GetValueOrDefault(new(projectId, organizationId, DirectFinancialCorrection.Payout, x.Id), payment.AmountRial),
                    "IRR", "stage_release", "posted", payment.StageSequence, null);
            })).OrderByDescending(x => x.OccurredAtUtc).ToArray();
    }

    public static async Task<IResult> ListReleaseRequestsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contexts = await GetContextsAsync(principal, db, ct);
        if (!contexts.Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();

        var projects = await ApprovedProjectsFor(db, organizationId).ToDictionaryAsync(x => x.ProjectId, ct);
        if (projects.Count == 0) return Results.Ok(Array.Empty<OrganizationPanelReleaseRequest>());

        var legacyIds = projects.Values.Where(x => !x.UsesDirectFunding).Select(x => x.ProjectId).ToArray();
        var approvedStages = await (
            from report in db.Set<ProgressReport>().AsNoTracking()
            join stage in db.Set<ExecutionStage>().AsNoTracking() on report.StageId equals stage.Id
            where legacyIds.Contains(report.ProjectId)
                && report.ProjectId == stage.ProjectId
                && report.Status == ProgressReportStatuses.Approved
                && report.ReviewedAtUtc != null
                && stage.Status == ExecutionStageStatuses.Completed
                && stage.CompletedAtUtc != null
            select new
            {
                report.Id, report.ProjectId, stage.SequenceNumber, stage.Title, report.Summary,
                ApprovedAtUtc = report.ReviewedAtUtc!.Value, stage.DisbursementLimitMinor, stage.DisbursementCurrency
            }).ToListAsync(ct);

        var rows = approvedStages.Select(x => new OrganizationPanelReleaseRequest(x.Id, x.ProjectId,
            projects[x.ProjectId].Title, x.SequenceNumber, x.Title, x.Summary, x.ApprovedAtUtc,
            x.DisbursementLimitMinor, x.DisbursementCurrency)).ToList();

        var directProjects = projects.Values.Where(x => x.UsesDirectFunding)
            .ToDictionary(x => x.ProjectId, x => x.Title);
        if (directProjects.Count > 0)
        {
            var keys = directProjects.Keys.Select(x => x.ToString("D")).ToArray();
            if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.ProjectId != null
                && keys.Contains(x.ProjectId) && x.Action == ApprovedReportPublication.RequestedAction, ct))
            {
                var publication = context.RequestServices.GetService<ApprovedReportPublication>();
                if (publication is null) return Results.StatusCode(503);
                var approved = await publication.ReadOrganizationStageReportsAsync(directProjects.Keys, ct);
                var projectIds = directProjects.Keys.ToArray();
                var assignments = await db.ProjectReceivingOrganizations.AsNoTracking().Where(x =>
                    x.RegisteredOrganizationId == organizationId && projectIds.Contains(x.ProjectId))
                    .ToDictionaryAsync(x => x.ProjectId, ct);
                var releaseEvents = await db.AuditEvents.AsNoTracking().Where(x =>
                    x.OrganizationId == organizationId.ToString() && x.ProjectId != null
                    && keys.Contains(x.ProjectId) && x.Action == AinehStageReleaseRequests.Action).ToListAsync(ct);
                var byReport = releaseEvents.ToLookup(x => (x.ProjectId, x.SubjectId));
                var canPay = releaseEvents.Count > 0 && (await new ScopedCapabilityService(db).AuthorizeAsync(principal,
                    PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.payout.record", ct)).Allowed;
                foreach (var report in approved)
                {
                    var requested = AinehStageReleaseRequests.RecordedAt(
                        byReport[(report.ProjectId.ToString("D"), report.ReportId.ToString("D"))],
                        report.ProjectId, report.Bind(assignments[report.ProjectId]));
                    rows.Add(new(report.ReportId, report.ProjectId, directProjects[report.ProjectId], report.StageNumber,
                        "", report.Text, report.ApprovedAtUtc, null, null, requested, canPay && requested.HasValue));
                }
            }
        }

        await tx.CommitAsync(ct);
        return Results.Ok(rows.OrderByDescending(x => x.ApprovedAtUtc).ThenBy(x => x.StageNumber).ThenBy(x => x.ReportId));
    }

    private static async Task<IResult> GetProjectCoverAsync(Guid organizationId, Guid projectId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!(await GetContextsAsync(principal, db, ct)).Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();
        var versionId = await ApprovedProjectsFor(db, organizationId).Where(x => x.ProjectId == projectId)
            .Select(x => (Guid?)x.VersionId).SingleOrDefaultAsync(ct);
        if (versionId is null) return Results.NotFound();
        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == versionId, ct);
        return await ProjectCoverEndpoints.VerifiedAsync(db, version, context, ct);
    }

    public static async Task<IResult> ListTransactionsAsync(Guid organizationId, ClaimsPrincipal principal,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contexts = await GetContextsAsync(principal, db, ct);
        if (!contexts.Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();

        var projects = await ApprovedProjectsFor(db, organizationId)
            .ToDictionaryAsync(x => x.ProjectId, ct);
        if (projects.Count == 0) return Results.Ok(Array.Empty<OrganizationPanelTransaction>());
        var projectIds = projects.Values.Where(x => !x.UsesDirectFunding).Select(x => x.ProjectId).ToArray();

        var journals = await db.LedgerJournals.AsNoTracking()
            .Where(x => projectIds.Contains(x.ProjectId)
                && (x.Kind == LedgerJournalKinds.PaymentReconciliation || x.Kind == LedgerJournalKinds.StageDisbursement))
            .Select(x => new
            {
                x.Id,
                x.ProjectId,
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
            projects[x.ProjectId].Title,
            x.AmountMinor,
            x.Currency,
            x.Kind == LedgerJournalKinds.PaymentReconciliation ? "receipt" : "ledger_release",
            reversedJournalIds.Contains(x.Id) ? "reversed" : "posted",
            x.ExecutionDisbursementId is { } disbursementId && stageNumbers.TryGetValue(disbursementId, out var stageNumber)
                ? stageNumber : null,
            null)).ToList();

        foreach (var project in projects.Values.Where(x => x.UsesDirectFunding))
        {
            var projection = await DirectFinancialCorrectionProjection.ReadLockedAsync(db, project.ProjectId, organizationId, ct);
            if (projection.Amounts is not { } amounts)
                return Results.Conflict(new { code = projection.Code });
            var entries = await ReadDirectEntriesAsync(db, organizationId, project.ProjectId, amounts, ct);
            transactions.AddRange(entries.Select(row => new OrganizationPanelTransaction(row.OccurredAtUtc, project.Title,
                row.AmountMinor, row.Currency, row.Kind == "receipt" ? "receipt" : "ledger_release",
                row.Status, row.StageNumber, row.ContributorType)));
        }
        await tx.CommitAsync(ct);
        return Results.Ok(transactions.OrderByDescending(row => row.OccurredAtUtc));
    }

    internal static async Task<IReadOnlyList<OrganizationPanelContext>> GetContextsAsync(
        ClaimsPrincipal principal, MoonDbContext db, CancellationToken ct)
    {
        var subjects = principal.FindAll("sub").Select(c => c.Value).ToArray();
        if (principal.Identity?.IsAuthenticated != true || subjects.Length != 1
            || string.IsNullOrWhiteSpace(subjects[0])) return [];
        var subject = subjects[0];
        var roles = principal.FindAll("roles").Select(c => c.Value).ToArray();
        var staged = roles.Any(AccountRoleContract.IsStagedRole);
        var roleId = staged ? SystemRoles.OrganizationManagerId : SystemRoles.SupervisorId;
        var roleCode = staged ? AccountRoleContract.OrganizationManager : SystemRoles.Supervisor;
        // The signed role AND current persisted membership must agree. No global
        // administrator bypass, default pilot mapping or browser-supplied scope.
        if (staged
            ? !AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.OrganizationManager, roles)
            : !roles.Contains(SystemRoles.Supervisor, StringComparer.Ordinal))
            return [];

        var contexts = await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join organization in db.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && organization.Status == "active"
                && (organization.Type == "supervisor" || organization.Type == "emdad")
                && role.Id == roleId && role.Code == roleCode
            orderby organization.Name, organization.Id
            select new OrganizationPanelContext(organization.Id, organization.Name))
            .ToListAsync(ct);
        return staged && contexts.Count != 1 ? [] : contexts;
    }

    private sealed class ApprovedProjectRow
    {
        public Guid ProjectId { get; init; }
        public Guid VersionId { get; init; }
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";
        public string StartupName { get; init; } = "";
        public string Status { get; init; } = "";
        public int VersionNumber { get; init; }
        public DateTimeOffset CreatedAtUtc { get; init; }
        public DateTimeOffset? ApprovedAtUtc { get; init; }
        public DateTimeOffset? PublishedAtUtc { get; init; }
        public long? FundingTargetMinor { get; init; }
        public string? FundingCurrency { get; init; }
        public bool HasCoverImage { get; init; }
        public bool UsesDirectFunding { get; init; }

        public OrganizationPanelProject ToProject() => new(ProjectId, Title, Status, VersionNumber,
            CreatedAtUtc, ApprovedAtUtc, PublishedAtUtc);

        public OrganizationPanelProjectDetails ToDetails(IReadOnlyList<OrganizationPanelProjectFinanceEntry> entries,
            decimal? received, decimal? paid, bool available) =>
            new(ToProject(), entries, Description, StartupName, FundingTargetMinor, FundingCurrency,
                FundingCurrency == null || UsesDirectFunding && FundingCurrency != "IRR" ? null : received,
                FundingCurrency == null || UsesDirectFunding && FundingCurrency != "IRR" ? null : paid,
                HasCoverImage, available);
    }

    private static IQueryable<ApprovedProjectRow> ApprovedProjectsFor(MoonDbContext db, Guid organizationId)
    {
        return from association in db.ProjectReceivingOrganizations.AsNoTracking()
            join project in db.Projects.AsNoTracking() on association.ProjectId equals project.Id
            join startup in db.Organizations.AsNoTracking() on project.OrganizationId equals startup.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Number = project.CurrentVersionNumber }
                equals new { version.ProjectId, Number = version.VersionNumber }
            let directApproval = db.AuditEvents.Any(x => x.SubjectType == "project"
                && x.SubjectId == project.Id.ToString() && x.ProjectId == x.SubjectId
                && x.OrganizationId == project.OrganizationId.ToString() && x.CorrelationId == association.CorrelationId
                && ((x.Action == "project.initial_approval" && x.ActorSubject == association.SelectedBySubject)
                    || (x.Action == ApprovedProjectPublication.CompletedAction
                        && x.ActorSubject == ApprovedProjectPublication.SystemActor
                        && project.PublishedBySubject == ApprovedProjectPublication.SystemActor)))
            where association.RegisteredOrganizationId == organizationId
                && association.ReviewedVersionNumber == version.VersionNumber
                && version.IsLocked && version.LockedAtUtc != null
                && (project.Status == ProjectStatuses.Approved || project.Status == ProjectStatuses.Published)
                && project.ApprovedAtUtc != null
                && (directApproval || (from decision in db.ProjectDecisions
                    join evaluation in db.ProjectEvaluations on decision.EvaluationId equals evaluation.Id
                    where decision.ProjectId == project.Id && decision.Outcome == ProjectDecisionOutcomes.Approve
                        && evaluation.ProjectId == project.Id && evaluation.ProjectVersionId == version.Id
                        && evaluation.Status == EvaluationStatuses.Completed && evaluation.HasConflict == false
                        && evaluation.CompletedAtUtc != null
                    select decision).Any())
            select new ApprovedProjectRow
            {
                ProjectId = project.Id,
                VersionId = version.Id,
                Title = version.Title,
                Description = version.Description,
                StartupName = startup.Name,
                Status = project.Status,
                VersionNumber = version.VersionNumber,
                CreatedAtUtc = project.CreatedAtUtc,
                ApprovedAtUtc = project.ApprovedAtUtc,
                PublishedAtUtc = project.PublishedAtUtc,
                FundingTargetMinor = version.FundingTargetMinor,
                FundingCurrency = version.FundingTargetCurrency,
                HasCoverImage = version.CoverImageDigest != null,
                UsesDirectFunding = directApproval
            };
    }
}
