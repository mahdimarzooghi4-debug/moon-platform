using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Claims;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record CreateProjectRequest(
    Guid OrganizationId,
    string Title,
    string Description,
    long? FundingTargetMinor = null,
    string? FundingTargetCurrency = null,
    JsonElement? ProposalData = null);

public sealed record AssignProjectOrganizationRequest(Guid OrganizationId);

public sealed record CreateProjectVersionRequest(
    string Title,
    string Description,
    long? FundingTargetMinor = null,
    string? FundingTargetCurrency = null,
    JsonElement? ProposalData = null);

public static class ProjectEndpoints
{
    public static IEndpointRouteBuilder MapProjectEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/projects").RequireAuthorization();

        group.MapPost("", async Task<IResult> (
            CreateProjectRequest request,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            var result = await projectService.CreateAsync(
                request.OrganizationId,
                request.Title,
                request.Description,
                request.FundingTargetMinor,
                request.FundingTargetCurrency,
                RequireActor(principal),
                context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(),
                cancellationToken,
                request.ProposalData?.GetRawText());

            return ToHttpResult(result, context, created: true);
        });

        group.MapGet("/organization/{organizationId:guid}", async Task<IResult> (
            Guid organizationId,
            ClaimsPrincipal principal,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            try
            {
                return Results.Ok(await projectService.ListForOrganizationAsync(
                    organizationId,
                    RequireActor(principal),
                    cancellationToken));
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
        });

        group.MapGet("/{projectId:guid}", async Task<IResult> (
            Guid projectId,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            var result = await projectService.GetAsync(
                projectId,
                RequireActor(principal),
                cancellationToken);

            return ToHttpResult(result, context);
        });

        group.MapPost("/{projectId:guid}/versions", async Task<IResult> (
            Guid projectId,
            CreateProjectVersionRequest request,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            var result = await projectService.AddVersionAsync(
                projectId,
                request.Title,
                request.Description,
                request.FundingTargetMinor,
                request.FundingTargetCurrency,
                RequireActor(principal),
                context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(),
                cancellationToken,
                request.ProposalData?.GetRawText());

            return ToHttpResult(result, context);
        });

        group.MapPost("/{projectId:guid}/submit", async Task<IResult> (
            Guid projectId,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            var result = await projectService.SubmitAsync(
                projectId,
                RequireActor(principal),
                context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);

            return ToHttpResult(result, context);
        });

        group.MapPut("/{projectId:guid}/receiving-organization", async Task<IResult> (
            Guid projectId, AssignProjectOrganizationRequest request, ClaimsPrincipal principal,
            HttpContext context, IProjectService projectService, CancellationToken cancellationToken) =>
        {
            var result = await projectService.AssignReceivingOrganizationAsync(
                projectId, request.OrganizationId, RequireActor(principal), context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(), cancellationToken);
            return ToHttpResult(result, context);
        }).RequireAuthorization(ProjectPolicies.Publisher);

        group.MapGet("/organization-assignments", async (MoonDbContext db, CancellationToken ct) =>
            Results.Ok(await (
                from project in db.Projects.AsNoTracking()
                join version in db.ProjectVersions.AsNoTracking()
                    on new { ProjectId = project.Id, Version = project.CurrentVersionNumber }
                    equals new { version.ProjectId, Version = version.VersionNumber }
                where project.Status == ProjectStatuses.Approved || project.Status == ProjectStatuses.Published
                orderby project.CreatedAtUtc descending
                select new
                {
                    projectId = project.Id,
                    version.Title,
                    project.Status,
                    project.AssignedOrganizationId,
                    locked = db.FundingCommitments.Any(commitment => commitment.ProjectId == project.Id)
                }).ToListAsync(ct)))
            .RequireAuthorization(ProjectPolicies.Publisher);

        group.MapGet("/receiving-organizations", async (MoonDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Organizations.AsNoTracking()
                .Where(x => x.Status == "active" && (x.Type == "emdad" || x.Type == "supervisor"))
                .OrderBy(x => x.Name)
                .Select(x => new { organizationId = x.Id, x.Name })
                .ToListAsync(ct)))
            .RequireAuthorization(ProjectPolicies.Publisher);

        group.MapPost("/{projectId:guid}/publish", async Task<IResult> (
            Guid projectId,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            CancellationToken cancellationToken) =>
        {
            var result = await projectService.PublishAsync(
                projectId,
                RequireActor(principal),
                context.TraceIdentifier,
                context.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);

            return ToHttpResult(result, context);
        }).RequireAuthorization(ProjectPolicies.Publisher);

        var publicProjects = endpoints.MapGroup("/api/v1/public/projects");
        publicProjects.MapGet("", async (MoonDbContext db, CancellationToken ct) =>
            Results.Ok(await PublicProjectCatalog.ListAsync(db, null, ct)));
        publicProjects.MapGet("/{projectId:guid}", async Task<IResult> (Guid projectId, MoonDbContext db, CancellationToken ct) =>
        {
            var project = (await PublicProjectCatalog.ListAsync(db, projectId, ct)).SingleOrDefault();
            return project is null ? Results.NotFound() : Results.Ok(project);
        });
        return endpoints;
    }

    private static IResult ToHttpResult(ProjectOperationResult result, HttpContext context, bool created = false)
    {
        if (result.Succeeded)
        {
            return created
                ? Results.Created($"/api/v1/projects/{result.Project!.ProjectId}", result.Project)
                : Results.Ok(result.Project);
        }

        var body = new
        {
            code = result.ErrorCode,
            message = result.ErrorMessage,
            correlation_id = context.TraceIdentifier
        };

        return result.ErrorCode switch
        {
            "project_not_found" => Results.NotFound(body),
            "project_access_denied" or "project_publish_actor_inactive" or "project_assignment_actor_inactive" =>
                Results.Json(body, statusCode: StatusCodes.Status403Forbidden),
            "project_organization_locked" or
            "project_version_locked" or
            "project_invalid_state" or
            "project_already_published" or
            "project_publish_invalid_state" or
            "project_publish_version_unlocked" or
            "project_publish_approval_missing" or
            "project_publish_evaluation_invalid" or
            "project_assignment_invalid_state" or
            "project_receiving_organization_required" => Results.Conflict(body),
            _ => Results.BadRequest(body)
        };
    }

    private static string RequireActor(ClaimsPrincipal principal)
    {
        var actor = principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(actor))
        {
            throw new InvalidOperationException("Authenticated identity is missing the required 'sub' claim.");
        }

        return actor;
    }
}
