using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProjectLifecycleReport(int? Stage, string Status);
public sealed record ProjectLifecycleView(Guid ProjectId, string Title, string Status, string FundingStatus, string? ReceivingOrganization,
    DateTimeOffset? StartedAtUtc, DateTimeOffset? StoppedAtUtc, DateTimeOffset? CompletedAtUtc,
    IReadOnlyList<ProjectLifecycleReport> Reports);
public sealed record AinehFollowupItem(Guid ProjectId, string Title, string StartupName);
public sealed record AinehFollowupPage(IReadOnlyList<AinehFollowupItem> Items, bool HasNextPage);

public static class ProjectLifecyclePanelEndpoints
{
    private const string StartAction = "execution.start.authorized";
    private const string StopAction = "execution.project.stopped";
    private const string CloseAction = "execution.operational_closed";
    private const string ReportAction = "execution.report.recorded";
    private const int PageSize = 25;

    public static void MapProjectLifecyclePanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/lifecycle", ReadStartupAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-followup/{projectId:guid}", ReadAinehAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapGet("/api/v1/creative-house/project-followup", ListAinehAsync).RequireAuthorization(ProjectPolicies.Publisher);
    }

    public static async Task<IResult> ReadStartupAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, projectId, ct))
            return Results.Forbid();
        return await ReadAsync(db, projectId, true, ct);
    }

    public static async Task<IResult> ReadAinehAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        return await ReadAsync(db, projectId, false, ct);
    }

    public static async Task<IResult> ListAinehAsync(int? page, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var number = page ?? 1;
        if (number < 1 || number > int.MaxValue / PageSize)
            return Results.BadRequest(new { code = "invalid_page" });
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        var projects = await (from project in db.Projects.AsNoTracking()
            join startup in db.Organizations.AsNoTracking() on project.OrganizationId equals startup.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Number = project.CurrentVersionNumber }
                equals new { version.ProjectId, Number = version.VersionNumber }
            where startup.Type == "startup" && project.SubmittedAtUtc != null
                && (project.Status == ProjectStatuses.Approved || project.Status == ProjectStatuses.Published
                    || project.Status == ProjectStatuses.Rejected)
            orderby project.SubmittedAtUtc descending, project.Id descending
            select new AinehFollowupItem(project.Id, version.Title, startup.Name))
            .Skip((number - 1) * PageSize).Take(PageSize + 1).ToListAsync(ct);
        return Results.Ok(new AinehFollowupPage(projects.Take(PageSize).ToArray(), projects.Count > PageSize));
    }

    private static async Task<bool> CanReadAinehAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct) =>
        caller.Identity?.IsAuthenticated == true && caller.HasClaim("roles", SystemRoles.ProductOwner)
        && caller.FindFirstValue("sub") is { Length: > 0 } subject
        && await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct);

    private static async Task<IResult> ReadAsync(MoonDbContext db, Guid projectId, bool includeDraft, CancellationToken ct)
    {
        var project = await (
            from p in db.Projects.AsNoTracking()
            join startup in db.Organizations.AsNoTracking() on p.OrganizationId equals startup.Id
            where p.Id == projectId && startup.Type == "startup"
            select p).SingleOrDefaultAsync(ct);
        if (project is null || (!includeDraft && (project.Status == ProjectStatuses.Draft || project.SubmittedAtUtc is null)))
            return Results.NotFound();
        var version = await db.ProjectVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.VersionNumber == project.CurrentVersionNumber, ct);
        if (version is null) return Results.NotFound();

        var key = projectId.ToString("D");
        var lifecycle = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key
            && (x.Action == StartAction || x.Action == StopAction || x.Action == CloseAction
                || x.Action == ReportAction || x.Action == DirectFundingClosure.Action)).ToListAsync(ct);
        var projectEvents = lifecycle.Where(x => x.SubjectType == "project" && x.SubjectId == key
            && x.OrganizationId == project.OrganizationId.ToString("D")).ToArray();
        var started = projectEvents.Where(x => x.Action == StartAction).ToArray();
        var stopped = projectEvents.Where(x => x.Action == StopAction).ToArray();
        var completed = projectEvents.Where(x => x.Action == CloseAction).ToArray();
        var uncertain = started.Length > 1 || stopped.Length > 1 || completed.Length > 1
            || (stopped.Length > 0 && completed.Length > 0);
        var state = uncertain ? "requires_review" : stopped.Length == 1 ? "stopped"
            : completed.Length == 1 ? "operationally_closed" : started.Length == 1 ? "started" : project.Status;
        var funding = "not_closed";
        if (lifecycle.Any(x => x.Action == DirectFundingClosure.Action))
        {
            var closure = await DirectFundingClosure.ReadCurrentAsync(db, projectId, ct);
            funding = closure.Code == "already_closed" ? closure.Closure?.Outcome ?? "requires_review" : "requires_review";
        }

        // Aineh can approve a shortfall redesign without changing the initial project version pointer.
        var redesign = await ShortfallRedesignCommands.ReadAsync(db, projectId, ct);
        var approvedRedesign = redesign.Last?.Kind == ShortfallRedesignCommands.Approved ? redesign.Last : null;
        var executionVersion = approvedRedesign is null ? version : await db.ProjectVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.Id == approvedRedesign.VersionId, ct);
        var reports = new List<ProjectLifecycleReport>();
        if (redesign.Code != "ok" || executionVersion is null)
            state = "requires_review";
        var plan = executionVersion is null ? null : CompleteProjectPlan.BuildReview(executionVersion);
        if (redesign.Code == "ok" && executionVersion is { IsLocked: true }
            && plan is { StructurallyComplete: true, PlanDigest: not null, Stages: not null }
            && (approvedRedesign is null || approvedRedesign.PlanDigest == plan.PlanDigest))
        {
            foreach (var stage in plan.Stages.Select(x => (int?)x.Number).Append(null))
            {
                var identity = new ReportIdentity(projectId, executionVersion.Id, plan.PlanDigest, stage);
                var scope = key + ":" + (stage?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
                var history = lifecycle.Where(x => x.Action == ReportAction && x.SubjectType == "approved_report" && x.SubjectId == scope);
                var events = new List<ApprovedReportEvent>();
                try
                {
                    foreach (var row in history)
                    {
                        var report = JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson ?? "null");
                        if (report?.Identity is null || report.ActorSubject != row.ActorSubject
                            || row.OrganizationId != project.OrganizationId.ToString("D"))
                            throw new InvalidOperationException("Invalid recorded report.");
                        if (report.Identity.ApprovedVersionId == executionVersion.Id)
                            events.Add(report);
                    }
                    var reportState = ApprovedReportingBoundary.Replay(identity, events.OrderBy(x => x.Revision));
                    reports.Add(new(stage, reportState.State));
                }
                catch (Exception e) when (e is InvalidOperationException or JsonException or OverflowException)
                {
                    reports.Add(new(stage, "requires_review"));
                }
            }
        }

        var receiver = await (from assignment in db.ProjectReceivingOrganizations.AsNoTracking()
            join organization in db.Organizations.AsNoTracking() on assignment.RegisteredOrganizationId equals organization.Id
            where assignment.ProjectId == projectId
            select organization.Name).SingleOrDefaultAsync(ct);
        return Results.Ok(new ProjectLifecycleView(projectId, executionVersion?.Title ?? version.Title, state, funding, receiver,
            started.Length == 1 ? started[0].OccurredAtUtc : null, stopped.Length == 1 ? stopped[0].OccurredAtUtc : null,
            completed.Length == 1 ? completed[0].OccurredAtUtc : null, reports));
    }
}
