using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Security.Claims;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Modules.AdminManagement;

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

        group.MapPut("/{projectId:guid}/cover", async Task<IResult> (
            Guid projectId,
            HttpRequest request,
            ClaimsPrincipal principal,
            HttpContext context,
            IProjectService projectService,
            MoonDbContext db,
            IAuditWriter auditWriter,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest(new { code = "project_cover_required", message = "Upload the project cover as multipart/form-data." });
            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length <= 0)
                return Results.BadRequest(new { code = "project_cover_required", message = "A project cover image is required." });
            if (file.Length > 5L * 1024L * 1024L)
                return Results.BadRequest(new { code = "project_cover_too_large", message = "The project cover must be 5 MB or smaller." });
            if (!new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/webp" }.Contains(file.ContentType))
                return Results.BadRequest(new { code = "project_cover_invalid_type", message = "The project cover must be JPEG, PNG, or WebP." });

            var actor = RequireActor(principal);
            var access = await projectService.GetAsync(projectId, actor, ct);
            if (!access.Succeeded) return ToHttpResult(access, context);
            if (access.Project!.Status != ProjectStatuses.Draft && access.Project.Status != ProjectStatuses.Rejected)
                return Results.Conflict(new { code = "project_cover_locked", message = "A project cover can only be changed on a draft awaiting resubmission." });

            await using var stream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(stream, ct);
            var optimized = await DisplayImageOptimizer.OptimizeAsync(stream.ToArray(), file.ContentType, file.FileName, DisplayImageKind.ProjectCover, ct);
            if (optimized is null)
                return Results.BadRequest(new { code = "project_cover_invalid_data", message = "Choose a valid static image within the supported dimensions." });

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var project = await db.Projects
                .FromSqlInterpolated<Project>($"SELECT * FROM moon.projects WHERE \"Id\" = {projectId} FOR UPDATE")
                .AsNoTracking()
                .SingleOrDefaultAsync(ct);
            if (project is null) return Results.NotFound(new { code = "project_not_found" });
            if (project.Status != ProjectStatuses.Draft && project.Status != ProjectStatuses.Rejected)
                return Results.Conflict(new { code = "project_cover_locked", message = "The project was submitted while the cover was uploading." });
            var version = await db.ProjectVersions
                .FromSqlInterpolated<ProjectVersion>($"SELECT * FROM moon.project_versions WHERE \"ProjectId\" = {projectId} AND \"VersionNumber\" = {project.CurrentVersionNumber} FOR UPDATE")
                .AsNoTracking()
                .SingleOrDefaultAsync(ct);
            if (version is null || version.IsLocked)
                return Results.Conflict(new { code = "project_cover_locked", message = "The current project version is locked." });

            var image = await db.ProjectCoverImages.SingleOrDefaultAsync(x => x.ProjectVersionId == version.Id, ct);
            var before = image is null ? null : JsonSerializer.Serialize(new { image.FileName, image.ContentType, image.SizeBytes });
            if (image is null)
            {
                image = new ProjectCoverImage { ProjectVersionId = version.Id };
                db.ProjectCoverImages.Add(image);
            }
            image.FileName = optimized.FileName;
            image.ContentType = optimized.ContentType;
            image.SizeBytes = optimized.Data.LongLength;
            image.ImageData = optimized.Data;
            image.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await auditWriter.AppendAsync(new AuditWriteRequest(
                actor, "project.cover.saved", "project", projectId.ToString(), context.TraceIdentifier,
                project.OrganizationId.ToString(), projectId.ToString(), before,
                JsonSerializer.Serialize(new { image.FileName, image.ContentType, image.SizeBytes }),
                context.Connection.RemoteIpAddress?.ToString()), ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(new { projectId, image.SizeBytes, image.ContentType, updatedAtUtc = image.UpdatedAtUtc });
        });

        var publicProjects = endpoints.MapGroup("/api/v1/public/projects");
        publicProjects.MapGet("", async (MoonDbContext db, CancellationToken ct) =>
            Results.Ok(await PublicProjectCatalog.ListAsync(db, null, ct)));
        publicProjects.MapGet("/{projectId:guid}", async Task<IResult> (Guid projectId, MoonDbContext db, CancellationToken ct) =>
        {
            var project = (await PublicProjectCatalog.ListAsync(db, projectId, ct)).SingleOrDefault();
            return project is null ? Results.NotFound() : Results.Ok(project);
        });
        publicProjects.MapGet("/{projectId:guid}/cover", async Task<IResult> (Guid projectId, MoonDbContext db, CancellationToken ct) =>
        {
            var image = await (
                from project in db.Projects.AsNoTracking()
                join version in db.ProjectVersions.AsNoTracking()
                    on new { ProjectId = project.Id, Version = project.CurrentVersionNumber }
                    equals new { version.ProjectId, Version = version.VersionNumber }
                join organization in db.Organizations.AsNoTracking() on project.OrganizationId equals organization.Id
                join cover in db.ProjectCoverImages.AsNoTracking() on version.Id equals cover.ProjectVersionId
                where project.Id == projectId && project.Status == ProjectStatuses.Published
                    && project.PublishedAtUtc.HasValue && project.ApprovedAtUtc.HasValue
                    && version.IsLocked && version.LockedAtUtc.HasValue
                    && organization.Type == "startup" && organization.Status == "active"
                select new { cover.ContentType, cover.ImageData }).SingleOrDefaultAsync(ct);
            return image is null ? Results.NotFound() : Results.File(image.ImageData, image.ContentType);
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
