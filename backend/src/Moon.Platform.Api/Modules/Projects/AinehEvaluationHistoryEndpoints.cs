using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehEvaluationHistoryRow(Guid Id, Guid ProjectId, string ProjectTitle, string StartupName, string Decision, DateTimeOffset OccurredAtUtc);
public sealed record AinehEvaluationHistoryPage(IReadOnlyList<AinehEvaluationHistoryRow> Items, bool HasNextPage);

public static class AinehEvaluationHistoryEndpoints
{
    // Allowlisted documentary initial-decision events only. No raw audit payload, actor or financial data.
    public static async Task<IResult> ListAsync(int? page, ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !caller.HasClaim("roles", SystemRoles.ProductOwner)) return Results.Forbid();
        const int size = 25;
        var current = page ?? 1;
        if (current < 1 || current > int.MaxValue / size) return Results.BadRequest(new { code = "invalid_page" });
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)) return Results.Forbid();
        var rows = await (from audit in db.AuditEvents.AsNoTracking()
            join project in db.Projects.AsNoTracking() on audit.ProjectId equals project.Id.ToString()
            join startup in db.Organizations.AsNoTracking() on project.OrganizationId equals startup.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, VersionNumber = project.CurrentVersionNumber }
                equals new { version.ProjectId, version.VersionNumber }
            where audit.SubjectType == "project" && audit.SubjectId == audit.ProjectId
                && audit.OrganizationId == project.OrganizationId.ToString()
                && startup.Type == "startup"
                && (audit.Action == "project.initial_approval" || audit.Action == "project.initial_rejection")
            orderby audit.OccurredAtUtc descending, audit.Id descending
            select new AinehEvaluationHistoryRow(audit.Id, project.Id, version.Title, startup.Name,
                audit.Action == "project.initial_approval" ? "APPROVE" : "REJECT", audit.OccurredAtUtc))
            .Skip((current - 1) * size).Take(size + 1).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehEvaluationHistoryPage(rows.Take(size).ToArray(), rows.Count > size));
    }
}
