using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record OrganizationPanelContext(Guid OrganizationId, string Name);
public sealed record OrganizationPanelProject(Guid ProjectId, string Title, string Status, int VersionNumber,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? ApprovedAtUtc, DateTimeOffset? PublishedAtUtc);

public static class OrganizationPanelEndpoints
{
    public static void MapOrganizationPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/contexts", ListAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects", ListProjectsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects/{projectId:guid}", GetProjectAsync).RequireAuthorization();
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
        return project is null ? Results.NotFound() : Results.Ok(project);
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
