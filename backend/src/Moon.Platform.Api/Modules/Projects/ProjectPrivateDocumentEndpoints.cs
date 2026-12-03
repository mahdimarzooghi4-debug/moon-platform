using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public static class ProjectPrivateDocumentEndpoints
{
    public static void MapProjectPrivateDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/private-document/{versionId:guid}", StartupAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-organization-review/{projectId:guid}/private-document/{versionId:guid}", ReviewAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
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

    private static async Task<IResult> VerifiedAsync(MoonDbContext db, ProjectVersion? version, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (version?.PrivateDocumentDigest is null) return Results.NotFound();
        var data = await db.Set<ProjectPrivateDocument>().AsNoTracking().Where(x => x.VersionId == version.Id)
            .Select(x => x.Data).SingleOrDefaultAsync(ct);
        if (!ProjectPrivateDocument.Matches(version.PrivateDocumentDigest, data)) return Results.StatusCode(503);
        return Results.File(data!, "application/pdf", fileDownloadName: "project-document.pdf");
    }
}
