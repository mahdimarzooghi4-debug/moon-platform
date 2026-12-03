using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.AdminManagement;

public sealed record AdminProjectOversightRow(Guid ProjectId, Guid StartupId, string StartupName, string Status,
    int CurrentVersionNumber, Guid? VersionId, string? Title, bool? IsLocked, string? FundingTargetMinor,
    string? FundingTargetCurrency, DateTimeOffset CreatedAtUtc,
    string? Description = null, IReadOnlyList<ReviewPlanSection>? PlanSections = null);
public sealed record AdminProjectOversightPage(IReadOnlyList<AdminProjectOversightRow> Items, int Page, int Total, int PageSize);

public static class AdminProjectOversightEndpoints
{
    private sealed class Row
    {
        public Guid ProjectId { get; init; }
        public Guid StartupId { get; init; }
        public string StartupName { get; init; } = "";
        public string Status { get; init; } = "";
        public int CurrentVersionNumber { get; init; }
        public Guid? VersionId { get; init; }
        public string? Title { get; init; }
        public bool? IsLocked { get; init; }
        public long? FundingTargetMinor { get; init; }
        public string? FundingTargetCurrency { get; init; }
        public DateTimeOffset CreatedAtUtc { get; init; }
        public AdminProjectOversightRow View() => new(ProjectId, StartupId, StartupName, Status,
            CurrentVersionNumber, VersionId, Title, IsLocked, FundingTargetMinor?.ToString(CultureInfo.InvariantCulture),
            FundingTargetCurrency, CreatedAtUtc);
    }
    private static IQueryable<Row> Rows(MoonDbContext db) =>
        from p in db.Projects.AsNoTracking()
        join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
        join version in db.ProjectVersions.AsNoTracking()
            on new { ProjectId = p.Id, VersionNumber = p.CurrentVersionNumber }
            equals new { version.ProjectId, version.VersionNumber } into current
        from v in current.DefaultIfEmpty()
        where owner.Type == "startup"
        select new Row { ProjectId=p.Id, StartupId=owner.Id, StartupName=owner.Name, Status=p.Status,
            CurrentVersionNumber=p.CurrentVersionNumber, VersionId=v == null ? null : v.Id,
            Title=v == null ? null : v.Title, IsLocked=v == null ? null : v.IsLocked,
            FundingTargetMinor=v == null ? null : v.FundingTargetMinor,
            FundingTargetCurrency=v == null ? null : v.FundingTargetCurrency, CreatedAtUtc=p.CreatedAtUtc };

    private static async Task<bool> Allowed(ClaimsPrincipal principal, IIdentitySyncService identity, CancellationToken ct)
    {
        var actor = await identity.GetCurrentAsync(principal, ct);
        return actor is { IsActive: true } && actor.IdentityRoles.Contains(SystemRoles.SystemAdmin, StringComparer.Ordinal);
    }
    public static async Task<IResult> ListAsync(int? page, string? q, ClaimsPrincipal principal,
        HttpContext http, IIdentitySyncService identity, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
            : null;
        if (!await Allowed(principal,identity,ct)) return Results.Forbid();
        var term=q?.Trim()??"";
        if(term.Length>200)return Results.BadRequest(new {code="search_too_long"});
        const int size=50;
        var current=Math.Clamp(page??1,1,int.MaxValue/size);
        var rows=Rows(db);
        if(term.Length>0)rows=rows.Where(x=>x.StartupName.Contains(term)||(x.Title!=null&&x.Title.Contains(term)));
        var total=await rows.CountAsync(ct);
        var items=await rows.OrderByDescending(x=>x.CreatedAtUtc).ThenBy(x=>x.ProjectId).Skip((current-1)*size).Take(size).ToListAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.Ok(new AdminProjectOversightPage(items.Select(x=>x.View()).ToArray(),current,total,size));
    }
    public static async Task<IResult> DetailAsync(string id, ClaimsPrincipal principal, HttpContext http,
        IIdentitySyncService identity, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
            : null;
        if(!await Allowed(principal,identity,ct))return Results.Forbid();
        if(!Guid.TryParse(id,out var projectId))return Results.NotFound();
        var row=await Rows(db).SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if (row is null) return Results.NotFound();
        var version = row.VersionId is Guid versionId
            ? await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.ProjectId == projectId, ct)
            : null;
        var view = row.View() with
        {
            Description = version?.Description,
            PlanSections = version is null ? null : CompleteProjectPlan.BuildReview(version).Sections
        };
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.Ok(view);
    }
    public static IResult RejectMutation(HttpContext http)
    {
        http.Response.Headers.CacheControl="no-store";
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
}
