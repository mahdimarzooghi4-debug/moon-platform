using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehReviewRow(Guid ProjectId, Guid VersionId, int VersionNumber, string Title,
    string Description, Guid StartupId, string StartupName, DateTimeOffset? SubmittedAtUtc,
    long? FundingTargetMinor, string? FundingTargetCurrency, string Status);
public sealed record AinehReviewPage(IReadOnlyList<AinehReviewRow> Items, int Total, int Page, int PageSize);

public static class AinehProjectReviewQueueEndpoints
{
    // EF must compose filters and ordering over member-initialized columns,
    // not a positional DTO constructor. Materialize the public DTO last.
    internal sealed class QueryRow
    {
        public Guid ProjectId { get; init; }
        public Guid VersionId { get; init; }
        public int VersionNumber { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public Guid StartupId { get; init; }
        public string StartupName { get; init; } = string.Empty;
        public DateTimeOffset? SubmittedAtUtc { get; init; }
        public long? FundingTargetMinor { get; init; }
        public string? FundingTargetCurrency { get; init; }
        public string Status { get; init; } = string.Empty;
    }

    internal static IQueryable<QueryRow> SubmittedRows(MoonDbContext db)
    {
        return from p in db.Projects.AsNoTracking()
                   join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
                   join version in db.ProjectVersions.AsNoTracking()
                       on new { ProjectId = p.Id, VersionNumber = p.CurrentVersionNumber }
                       equals new { version.ProjectId, version.VersionNumber }
                   where owner.Type == "startup" && p.SubmittedAtUtc != null
                         && p.Status == ProjectStatuses.Submitted && version.IsLocked && version.LockedAtUtc != null
                   select new QueryRow
                   {
                       ProjectId = p.Id, VersionId = version.Id, VersionNumber = version.VersionNumber,
                       Title = version.Title, Description = version.Description,
                       StartupId = owner.Id, StartupName = owner.Name, SubmittedAtUtc = p.SubmittedAtUtc,
                       FundingTargetMinor = version.FundingTargetMinor,
                       FundingTargetCurrency = version.FundingTargetCurrency, Status = p.Status
                   };
    }

    public static async Task<IResult> ListAsync(int? page, string? q, Guid? projectId, ClaimsPrincipal principal,
        HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.ProductOwner)) return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)) return Results.Forbid();
        var term = q?.Trim() ?? "";
        if (term.Length > 200) return Results.BadRequest(new { code = "search_too_long" });
        const int size = 30;
        var current = Math.Clamp(page ?? 1, 1, int.MaxValue / size);
        var rows = SubmittedRows(db);
        if (projectId.HasValue) rows = rows.Where(x => x.ProjectId == projectId.Value);
        if (term.Length > 0) rows = rows.Where(x => x.Title.Contains(term) || x.StartupName.Contains(term));
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(x => x.SubmittedAtUtc).ThenBy(x => x.ProjectId)
            .Skip((current - 1) * size).Take(size)
            .Select(x => new AinehReviewRow(x.ProjectId, x.VersionId, x.VersionNumber, x.Title,
                x.Description, x.StartupId, x.StartupName, x.SubmittedAtUtc,
                x.FundingTargetMinor, x.FundingTargetCurrency, x.Status)).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehReviewPage(items,total,current,size));
    }
}
