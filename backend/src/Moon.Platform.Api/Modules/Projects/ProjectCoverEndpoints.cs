using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public static class ProjectCoverEndpoints
{
    public static void MapProjectCoverEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/cover/{versionId:guid}", StartupAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-organization-review/{projectId:guid}/cover/{versionId:guid}", ReviewAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/cover", PublicAsync);
    }

    private static async Task<IResult> StartupAsync(Guid projectId, Guid versionId, ClaimsPrincipal caller,
        HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, projectId, ct))
            return Results.Forbid();
        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.ProjectId == projectId, ct);
        return await VerifiedAsync(db, version, http, ct);
    }

    private static async Task<IResult> ReviewAsync(Guid projectId, Guid versionId, ClaimsPrincipal caller,
        HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(caller), ct);
        if (!await AinehWorkspaceAdmission.CanReadProjectReviewAsync(db, caller, ct)) return Results.Forbid();
        var admitted = await AinehProjectReviewQueueEndpoints.SubmittedRows(db)
            .AnyAsync(x => x.ProjectId == projectId && x.VersionId == versionId, ct);
        if (!admitted) return Results.NotFound();
        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.ProjectId == projectId, ct);
        return await VerifiedAsync(db, version, http, ct);
    }

    private static async Task<IResult> PublicAsync(Guid projectId, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        var version = await (from p in db.Projects.AsNoTracking()
            join v in db.ProjectVersions.AsNoTracking() on new { ProjectId = p.Id, Version = p.CurrentVersionNumber }
                equals new { v.ProjectId, Version = v.VersionNumber }
            join o in db.Organizations.AsNoTracking() on p.OrganizationId equals o.Id
            where p.Id == projectId && p.Status == ProjectStatuses.Published && p.PublishedAtUtc != null
                && p.ApprovedAtUtc != null && v.IsLocked && v.LockedAtUtc != null
                && o.Type == "startup" && o.Status == "active"
            select v).SingleOrDefaultAsync(ct);
        return await VerifiedAsync(db, version, http, ct);
    }

    internal static async Task<IResult> VerifiedAsync(MoonDbContext db, ProjectVersion? version, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (version?.CoverImageDigest is null) return Results.NotFound();
        var data = await db.Set<ProjectCoverImage>().AsNoTracking().Where(x => x.VersionId == version.Id)
            .Select(x => x.Data).SingleOrDefaultAsync(ct);
        if (!ProjectCover.Matches(version.CoverImageDigest, data)) return Results.StatusCode(503);
        return Results.File(data!, "image/webp", enableRangeProcessing: false);
    }
}
