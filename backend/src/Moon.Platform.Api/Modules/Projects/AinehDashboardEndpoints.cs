using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehDashboardSnapshot(int ActiveRegisteredStartups, int PendingStartupApplications,
    int PendingStartupActivations, int SubmittedProjectReviewQueue, int PublishedProjects, DateTimeOffset AsOfUtc);

public static class AinehDashboardEndpoints
{
    public static async Task<IResult> ReadAsync(ClaimsPrincipal principal, HttpContext http, MoonDbContext db,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.ProductOwner)) return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)) return Results.Forbid();
        var active = await db.Organizations.AsNoTracking().CountAsync(x => x.Type == "startup" && x.Status == "active", ct);
        var pending = await db.StartupApplications.AsNoTracking().CountAsync(x => x.Status == "pending_review", ct);
        var activating = await db.StartupApplications.AsNoTracking().CountAsync(x => x.Status == "pending_activation", ct);
        var submitted = await AinehProjectReviewQueueEndpoints.SubmittedRows(db).CountAsync(ct);
        var published = await (from p in db.Projects.AsNoTracking()
                               join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
                               where owner.Type == "startup" && p.Status == ProjectStatuses.Published
                               select p.Id).CountAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehDashboardSnapshot(active, pending, activating, submitted, published, DateTimeOffset.UtcNow));
    }
}
