using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehDashboardSnapshot(int? ActiveRegisteredStartups, int PendingStartupApplications,
    int PendingStartupActivations, int? SubmittedProjectReviewQueue, int? PublishedProjects,
    DateTimeOffset AsOfUtc, string AccessScope);

public static class AinehDashboardEndpoints
{
    public static async Task<IResult> ReadAsync(ClaimsPrincipal principal, HttpContext http, MoonDbContext db,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject))
            return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);

        // Startup application counts are derived from the same population already
        // readable by active Aineh product-owner/evaluator memberships. Do not
        // extend the existing project read gate or any command authorization.
        var mayReadApplications = await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join house in db.Organizations.AsNoTracking() on membership.OrganizationId equals house.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && house.Type == "creative_house" && house.Status == "active"
                && ((role.Id == SystemRoles.ProductOwnerId && role.Code == SystemRoles.ProductOwner)
                    || (role.Id == SystemRoles.EvaluatorId && role.Code == SystemRoles.Evaluator))
            select membership.Id).AnyAsync(ct);
        if (!mayReadApplications) return Results.Forbid();

        var full = principal.HasClaim("roles", SystemRoles.ProductOwner)
            && await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct);
        var pending = await db.StartupApplications.AsNoTracking().CountAsync(x => x.Status == "pending_review", ct);
        var activating = await db.StartupApplications.AsNoTracking().CountAsync(x => x.Status == "pending_activation", ct);
        int? active = null, submitted = null, published = null;
        if (full)
        {
            active = await db.Organizations.AsNoTracking().CountAsync(x => x.Type == "startup" && x.Status == "active", ct);
            submitted = await AinehProjectReviewQueueEndpoints.SubmittedRows(db).CountAsync(ct);
            published = await (from p in db.Projects.AsNoTracking()
                               join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
                               where owner.Type == "startup" && p.Status == ProjectStatuses.Published
                               select p.Id).CountAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehDashboardSnapshot(active, pending, activating, submitted, published,
            DateTimeOffset.UtcNow, full ? "full" : "applications_only"));
    }
}
