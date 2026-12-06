using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public static class AinehStageReleaseRequests
{
    internal const string Action = "execution.stage_release.requested";
    private const string SubjectType = "stage_release_request";

    internal sealed record RequestBinding(Guid ReportId, Guid VersionId, int StageNumber,
        Guid ApprovalEventId, Guid AssociationId, Guid OrganizationId);

    public static async Task<IResult> RegisterAsync(Guid projectId, Guid reportId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (projectId == Guid.Empty || reportId == Guid.Empty) return Results.BadRequest();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller, "stage.performance.approve", ct))
            return Results.Forbid();
        var publication = context.RequestServices.GetService<ApprovedReportPublication>();
        if (publication is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var assignment = await (from row in db.ProjectReceivingOrganizations.AsNoTracking()
            join organization in db.Organizations.AsNoTracking() on row.RegisteredOrganizationId equals organization.Id
            where row.ProjectId == projectId && organization.Status == "active"
                && (organization.Type == "supervisor" || organization.Type == "emdad")
            select row).SingleOrDefaultAsync(ct);
        if (assignment is null) return Results.NotFound();

        var reports = await publication.ReadOrganizationStageReportsAsync([projectId], ct, reportId);
        var report = reports.SingleOrDefault();
        if (report is null) return Results.Conflict(new { code = "stage_approval_required" });

        var binding = report.Bind(assignment);
        var projectKey = projectId.ToString("D");
        var prior = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey && x.Action == Action
            && x.SubjectId == reportId.ToString()).ToListAsync(ct);
        if (RecordedAt(prior, projectId, binding) is { } recorded)
        {
            await tx.CommitAsync(ct);
            return Results.Ok(new { requestedAtUtc = recorded });
        }

        // Registering the request preserves the approved report for the receiving
        // organization. Only the payout workflow can record a payment.
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.ProjectId == projectKey
            && x.SubjectType == "project" && x.SubjectId == projectKey
            && (x.Action == "execution.project.stopped" || x.Action == "execution.operational_closed"), ct))
            return Results.Conflict(new { code = "stage_release_request_closed" });

        var id = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(
            caller.FindFirstValue("sub")!, Action, SubjectType, reportId.ToString("D"), Guid.NewGuid().ToString("D"),
            OrganizationId: assignment.RegisteredOrganizationId.ToString("D"), ProjectId: projectKey,
            AfterJson: JsonSerializer.Serialize(binding)), ct);
        var requestedAtUtc = await db.AuditEvents.Where(x => x.Id == id).Select(x => x.OccurredAtUtc).SingleAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { requestedAtUtc });
    }

    internal static DateTimeOffset? RecordedAt(IEnumerable<AuditEvent> events, Guid projectId, RequestBinding binding)
    {
        var key = binding.ReportId.ToString("D");
        var row = events.SingleOrDefault(x => x.Action == Action && x.SubjectId == key);
        if (row is null) return null;
        if (row.SubjectType != SubjectType || row.ProjectId != projectId.ToString("D")
            || row.OrganizationId != binding.OrganizationId.ToString("D") || string.IsNullOrWhiteSpace(row.ActorSubject)
            || JsonSerializer.Deserialize<RequestBinding>(row.AfterJson ?? "null") != binding)
            throw new InvalidOperationException("Invalid stage release request lineage.");
        return row.OccurredAtUtc;
    }
}
