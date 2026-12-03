using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.CompanyRegistration;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record AdminProjectRecord(Guid Id, Guid ProjectId, string ProjectTitle, string Action, DateTimeOffset OccurredAtUtc);
public sealed record AdminDashboardActivity(Guid Id, string Action, DateTimeOffset OccurredAtUtc);

public sealed record AdminDashboardSnapshot(
    int ActiveRegisteredOrganizations, int ActiveRegisteredCompanies, int ActiveRegisteredStartups,
    int PublishedProjects, int? PendingCompanyApplications, int? PendingCompanyActivations,
    IReadOnlyList<AdminDashboardActivity> RecentActivity, DateTimeOffset AsOfUtc,
    int ProjectsAwaitingFee);

public static class AdminDashboardEndpoints
{
    public static void MapAdminDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/admin/dashboard", ReadAsync)
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin)
            .AddEndpointFilter<ActiveMoonAdminFilter>();
        var records = endpoints.MapGroup("/api/v1/admin/project-records")
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin).AddEndpointFilter<ActiveMoonAdminFilter>();
        records.MapGet("", ListProjectRecordsAsync);
        records.MapGet("/{id:guid}", ReadProjectRecordAsync);
    }

    public static async Task<IResult> ReadAsync(ClaimsPrincipal principal, HttpContext context,
        IIdentitySyncService identity, IConfiguration config, MoonDbContext db, CancellationToken ct)
    {
        var actor = await identity.GetCurrentAsync(principal, ct);
        if (actor is not { IsActive: true } || !actor.IdentityRoles.Contains(SystemRoles.SystemAdmin, StringComparer.Ordinal))
            return Results.Forbid();

        context.Response.Headers.CacheControl = "no-store";
        // Consistent read snapshot; no external integrations or business mutations.
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
            : null;
        var active = await db.Organizations.AsNoTracking().Where(x => x.Status == "active")
            .GroupBy(x => x.Type).Select(g => new { Type = g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(string type) => active.SingleOrDefault(x => x.Type == type)?.Count ?? 0;
        var published = await db.Projects.AsNoTracking().CountAsync(x => x.Status == ProjectStatuses.Published, ct);
        // Pending company application counts use the existing review feature gate.
        int? pending = null, activation = null;
        if (CompanyApplicationReviewEndpoints.MayRead(actor, config))
        {
            pending = await db.CompanyApplications.AsNoTracking().CountAsync(x => x.Status == "pending_review", ct);
            activation = await db.CompanyApplications.AsNoTracking().CountAsync(x => x.Status == "pending_activation", ct);
        }
        // Only known nonfinancial identity events; never return actor subjects, raw audit
        // JSON, IPs or inferred actor roles. A stored event is not financial evidence.
        var actions = new[] { "organization.registered", "identity.organization.created", "identity.organization.activated",
            "identity.organization.deactivated", "identity.membership.created",
            "identity.membership.activated", "identity.membership.deactivated" };
        var activity = await db.AuditEvents.AsNoTracking().Where(x => actions.Contains(x.Action))
            .OrderByDescending(x => x.OccurredAtUtc).ThenBy(x => x.Id).Take(10)
            .Select(x => new AdminDashboardActivity(x.Id, x.Action, x.OccurredAtUtc)).ToListAsync(ct);
        var projectsAwaitingFee = await db.Projects.AsNoTracking().CountAsync(project =>
            (project.Status == ProjectStatuses.Submitted || project.Status == ProjectStatuses.Approved)
            && !db.AuditEvents.Any(item => item.Action == "project.fee.record" && item.SubjectType == "project"
                && item.SubjectId == project.Id.ToString()), ct);
        var result = new AdminDashboardSnapshot(Count("supervisor") + Count("emdad"),
            Count("company"), Count("startup"), published, pending, activation, activity, DateTimeOffset.UtcNow, projectsAwaitingFee);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Results.Ok(result);
    }
    private static readonly Dictionary<string, string[]> ReportActions = new(StringComparer.Ordinal)
    {
        ["evaluation"] = ["project.submitted", "project.initial_approval", "project.initial_rejection"],
        ["execution"] = ["project.publication_completed", "execution.operational_closed"],
        ["reports"] = ["execution.report.recorded"],
        ["finance"] = ["project.fee.record", "finance.correction.requested", "finance.correction.approved"]
    };
    private static readonly string[] ProjectRecordActions = ReportActions.Values.SelectMany(actions => actions).ToArray();

    private static IQueryable<AdminProjectRecord> ProjectRecords(MoonDbContext db) =>
        from audit in db.AuditEvents.AsNoTracking()
        join project in db.Projects.AsNoTracking() on audit.ProjectId equals project.Id.ToString()
        join version in db.ProjectVersions.AsNoTracking()
            on new { ProjectId = project.Id, VersionNumber = project.CurrentVersionNumber }
            equals new { version.ProjectId, version.VersionNumber }
        where ProjectRecordActions.Contains(audit.Action)
        select new AdminProjectRecord(audit.Id, project.Id, version.Title, audit.Action, audit.OccurredAtUtc);

    private static async Task<IResult> ListProjectRecordsAsync(int? page, string? category, string? q, int? days, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var query = q?.Trim() ?? "";
        if (page is < 1 or > 10000 || query.Length > 200 || days is not (null or 7 or 30 or 90))
            return Results.BadRequest();
        var records = ProjectRecords(db);
        if (!string.IsNullOrEmpty(category))
        {
            if (!ReportActions.TryGetValue(category, out var actions)) return Results.BadRequest();
            records = records.Where(row => actions.Contains(row.Action));
        }
        if (query.Length > 0) records = records.Where(row => row.ProjectTitle.Contains(query));
        if (days is int period)
        {
            var cutoff = DateTimeOffset.UtcNow.AddDays(-period);
            records = records.Where(row => row.OccurredAtUtc >= cutoff);
        }
        const int pageSize = 25;
        var rows = await records.OrderByDescending(row => row.OccurredAtUtc).ThenBy(row => row.Id)
            .Skip(((page ?? 1) - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        return Results.Ok(new { items = rows.Take(pageSize), hasNextPage = rows.Count > pageSize });
    }

    private static async Task<IResult> ReadProjectRecordAsync(Guid id, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var row = await ProjectRecords(db).SingleOrDefaultAsync(item => item.Id == id, ct);
        return row is null ? Results.NotFound() : Results.Ok(row);
    }

}
