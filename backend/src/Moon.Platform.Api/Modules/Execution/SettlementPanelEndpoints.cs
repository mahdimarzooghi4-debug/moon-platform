using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record SettlementPanelStatus(Guid ProjectId, string Title, string Status);

public static class SettlementPanelEndpoints
{
    public static void MapSettlementPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/settlements", OrganizationAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/settlement", MoonAsync).RequireAuthorization();
    }

    public static async Task<IResult> OrganizationAsync(Guid organizationId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.settlement.record", ct);
        if (!auth.Allowed)
            return Results.Forbid();

        var organizationKey = organizationId.ToString("D");
        var reportProjects = db.AuditEvents.AsNoTracking().Where(x => x.OrganizationId == organizationKey
            && x.Action == DirectFinancialSettlement.ReportAction).Select(x => x.ProjectId);
        var projects = await db.ProjectReceivingOrganizations.AsNoTracking()
            .Where(x => x.RegisteredOrganizationId == organizationId && reportProjects.Contains(x.ProjectId.ToString()))
            .OrderBy(x => x.ProjectId).Select(x => x.ProjectId).ToListAsync(ct);

        var result = new List<SettlementPanelStatus>(projects.Count);
        foreach (var project in projects)
            result.Add(await ReadAsync(db, project, organizationId, ct));
        return Results.Ok(result);
    }

    public static async Task<IResult> MoonAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller, "moon", null, "finance.settlement.verify", ct);
        if (!auth.Allowed)
            return Results.Forbid();

        var receiving = await db.ProjectReceivingOrganizations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (receiving is null)
            return Results.NotFound();
        return Results.Ok(await ReadAsync(db, projectId, receiving.RegisteredOrganizationId, ct));
    }

    private static async Task<SettlementPanelStatus> ReadAsync(MoonDbContext db, Guid projectId, Guid organizationId,
        CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var key = projectId.ToString("D");
        var reportRows = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key
            && x.Action == DirectFinancialSettlement.ReportAction).Take(2).ToListAsync(ct);
        if (reportRows.Count != 1)
            return new(projectId, "", reportRows.Count == 0 ? "not_recorded" : "requires_review");

        DirectSettlementReport? baseline;
        try
        {
            baseline = JsonSerializer.Deserialize<DirectSettlementReport>(reportRows[0].AfterJson ?? "null");
        }
        catch (JsonException)
        {
            return new(projectId, "", "requires_review");
        }

        if (baseline?.Snapshot?.Identity is not { } identity
            || identity.ProjectId != projectId || identity.OrganizationId != organizationId)
            return new(projectId, "", "requires_review");

        var title = await db.ProjectVersions.AsNoTracking().Where(x => x.ProjectId == projectId && x.Id == identity.VersionId)
            .Select(x => x.Title).SingleOrDefaultAsync(ct) ?? "";
        var corrected = await DirectCorrectedSettlement.ReadCurrentAsync(db, identity, ct);
        var ordinary = corrected.Code == "settlement_not_recorded"
            ? await DirectFinancialSettlement.ReadCurrentAsync(db, identity, ct) : null;
        var status = corrected.Code switch
        {
            "verified" => "corrected_verified",
            "reported" => "corrected_reported",
            "settlement_not_recorded" when ordinary?.Code == "verified" => "verified",
            "settlement_not_recorded" when ordinary?.Code == "reported" => "reported",
            _ => "requires_review"
        };
        return new(projectId, title, status);
    }
}
