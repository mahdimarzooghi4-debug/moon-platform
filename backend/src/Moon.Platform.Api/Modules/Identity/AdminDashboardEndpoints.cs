using Moon.Platform.Api.Modules.Funding;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.CompanyRegistration;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record AdminDashboardActivity(Guid Id, string Action, DateTimeOffset OccurredAtUtc);

public sealed record AdminDashboardWorkItem(Guid Id, string Name, string Status);
public sealed record AdminDashboardSnapshot(
    int ActiveRegisteredOrganizations, int ActiveRegisteredCompanies, int ActiveRegisteredStartups,
    int PublishedProjects, int? PendingCompanyApplications, int? PendingCompanyActivations,
    IReadOnlyList<AdminDashboardActivity> RecentActivity, DateTimeOffset AsOfUtc,
    IReadOnlyList<AdminDashboardWorkItem> OrganizationsForAccountReview, int ProjectsAwaitingFee);

public static class AdminDashboardEndpoints
{
    public static void MapAdminDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/admin/dashboard", ReadAsync)
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin)
            .AddEndpointFilter<ActiveMoonAdminFilter>();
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
        var receivingOrganizations = db.Organizations.AsNoTracking().Where(row => row.Status == "active"
            && (row.Type == "supervisor" || row.Type == "emdad"));
        var latestAccounts = db.OfficialAccountEvents.AsNoTracking().Where(row => !db.OfficialAccountEvents
            .Any(next => next.OrganizationId == row.OrganizationId && next.Revision > row.Revision));
        var accountsForReview = await (
            from organization in receivingOrganizations
            join account in latestAccounts on organization.Id equals account.OrganizationId
            where account.Kind == OfficialAccountHistory.Registered
            orderby account.OccurredAtUtc descending, organization.Id
            select new AdminDashboardWorkItem(organization.Id, organization.Name, "registration_recorded"))
            .Take(10).ToListAsync(ct);
        var projectsAwaitingFee = await db.Projects.AsNoTracking().CountAsync(project =>
            (project.Status == ProjectStatuses.Submitted || project.Status == ProjectStatuses.Approved)
            && !db.AuditEvents.Any(item => item.Action == "project.fee.record" && item.SubjectType == "project"
                && item.SubjectId == project.Id.ToString()), ct);
        var result = new AdminDashboardSnapshot(Count("supervisor") + Count("emdad"),
            Count("company"), Count("startup"), published, pending, activation, activity, DateTimeOffset.UtcNow, accountsForReview, projectsAwaitingFee);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Results.Ok(result);
    }
}
