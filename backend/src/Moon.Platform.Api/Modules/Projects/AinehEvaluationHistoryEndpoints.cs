using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehEvaluationHistoryRow(Guid Id, Guid ProjectId, string ProjectTitle, string StartupName,
    string Decision, DateTimeOffset OccurredAtUtc, string Category = "INITIAL", int? StageSequence = null,
    int? Revision = null, int? ReviewedVersionNumber = null, string? ReviewedTitle = null);
public sealed record AinehEvaluationHistoryPage(IReadOnlyList<AinehEvaluationHistoryRow> Items, bool HasNextPage);

public static class AinehEvaluationHistoryEndpoints
{
    // Only actual decision events; never return raw payloads, actor, evidence refs or financial information.
    // Report decisions must also survive the same replay boundary used by the report write path.
    public static async Task<IResult> ListAsync(int? page, ClaimsPrincipal caller, HttpContext http, MoonDbContext db,
        CancellationToken ct, string? category = null, string? decision = null)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !caller.HasClaim("roles", SystemRoles.ProductOwner)) return Results.Forbid();
        const int size = 25;
        var current = page ?? 1;
        if (current < 1 || current > int.MaxValue / size
            || category is not (null or "INITIAL" or "STAGE" or "FINAL")
            || decision is not (null or "APPROVE" or "REJECT"))
            return Results.BadRequest(new { code = "invalid_history_filter" });
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        if (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct)) return Results.Forbid();

        // The persisted report writer uses System.Text.Json. PostgreSQL parses the
        // actual JSON property, not substring guesses. Malformed report data fails closed.
        // CASE ensures unrelated audit actions are not parsed.
        var events = db.AuditEvents.FromSqlRaw("""
            SELECT * FROM moon.audit_events
            WHERE ("SubjectType" = 'project' AND "Action" IN ('project.initial_approval','project.initial_rejection'))
               OR (CASE WHEN "SubjectType" = 'approved_report' AND "Action" = 'execution.report.recorded'
                   THEN ("AfterJson"::jsonb ->> 'Kind') IN ('APPROVED','REJECTED')
                   ELSE FALSE END)
            """).AsNoTracking();
        // Keep category and decision filters in SQL before paging. The second JSON
        // predicate also validates the persisted report kind independently of raw text.
        if (category == "INITIAL") events = events.Where(a => a.SubjectType == "project");
        if (category == "STAGE") events = events.Where(a => a.SubjectType == "approved_report" && !a.SubjectId.EndsWith(":final"));
        if (category == "FINAL") events = events.Where(a => a.SubjectType == "approved_report" && a.SubjectId.EndsWith(":final"));
        if (decision is not null)
        {
            var initialAction = decision == "APPROVE" ? "project.initial_approval" : "project.initial_rejection";
            var reportKind = decision == "APPROVE" ? "APPROVED" : "REJECTED";
            var filtered = db.AuditEvents.FromSqlInterpolated($"""
                SELECT * FROM moon.audit_events
                WHERE ("SubjectType" = 'project' AND "Action" = {initialAction})
                   OR (CASE WHEN "SubjectType" = 'approved_report' AND "Action" = 'execution.report.recorded'
                       THEN ("AfterJson"::jsonb ->> 'Kind') = {reportKind}
                       ELSE FALSE END)
                """).AsNoTracking();
            events = from candidate in events join allowed in filtered on candidate.Id equals allowed.Id select candidate;
        }
        try
        {
            var rows = await (from audit in events
                join project in db.Projects.AsNoTracking() on audit.ProjectId equals project.Id.ToString()
                join startup in db.Organizations.AsNoTracking() on project.OrganizationId equals startup.Id
                join version in db.ProjectVersions.AsNoTracking()
                    on new { ProjectId = project.Id, VersionNumber = project.CurrentVersionNumber }
                    equals new { version.ProjectId, version.VersionNumber }
                where audit.OrganizationId == project.OrganizationId.ToString() && startup.Type == "startup"
                    && ((audit.SubjectType == "project" && audit.SubjectId == audit.ProjectId)
                        || audit.SubjectType == "approved_report")
                orderby audit.OccurredAtUtc descending, audit.Id descending
                select new { Audit = audit, ProjectId = project.Id, CurrentTitle = version.Title, StartupName = startup.Name })
                .Skip((current - 1) * size).Take(size + 1).ToListAsync(ct);
            var results = new List<AinehEvaluationHistoryRow>();
            var verified = new Dictionary<string, List<ApprovedReportEvent>>(StringComparer.Ordinal);
            foreach (var row in rows.Take(size))
            {
                var a = row.Audit;
                Guid? versionId = null;
                string kind, type;
                int? stage = null, revision = null;
                if (a.SubjectType == "project")
                {
                    type = "INITIAL";
                    kind = a.Action == "project.initial_approval" ? "APPROVE" : "REJECT";
                    // Historical records without a version pointer are explicitly unpinned.
                    if (!string.IsNullOrWhiteSpace(a.AfterJson))
                    {
                        using var json = JsonDocument.Parse(a.AfterJson);
                        if (json.RootElement.ValueKind == JsonValueKind.Object
                            && json.RootElement.TryGetProperty("VersionId", out var value)
                            && value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var pinned))
                            versionId = pinned;
                    }
                }
                else
                {
                    var e = JsonSerializer.Deserialize<ApprovedReportEvent>(a.AfterJson ?? "null");
                    if (e?.Identity is null || !ApprovedReportingBoundary.ValidIdentity(e.Identity)
                        || e.Identity.ProjectId != row.ProjectId || e.ActorSubject != a.ActorSubject
                        || e.Kind is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Rejected))
                        return InvalidHistory();
                    var scope = row.ProjectId.ToString("D") + ":" + (e.Identity.StageSequence?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
                    if (a.SubjectId != scope) return InvalidHistory();
                    if (!verified.TryGetValue(scope, out var history))
                    {
                        var records = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == "approved_report"
                            && x.SubjectId == scope && x.Action == "execution.report.recorded").ToListAsync(ct);
                        history = [];
                        foreach (var record in records)
                        {
                            var item = JsonSerializer.Deserialize<ApprovedReportEvent>(record.AfterJson ?? "null");
                            if (item?.Identity is null || item.ActorSubject != record.ActorSubject
                                || record.ProjectId != a.ProjectId || record.OrganizationId != a.OrganizationId)
                                return InvalidHistory();
                            history.Add(item);
                        }
                        history = history.OrderBy(x => x.Revision).ToList();
                        _ = ApprovedReportingBoundary.Replay(e.Identity, history);
                        verified.Add(scope, history);
                    }
                    if (!history.Contains(e)) return InvalidHistory();
                    type = e.Identity.StageSequence.HasValue ? "STAGE" : "FINAL";
                    kind = e.Kind == ApprovedReportingBoundary.Approved ? "APPROVE" : "REJECT";
                    stage = e.Identity.StageSequence;
                    revision = e.Revision;
                    versionId = e.Identity.ApprovedVersionId;
                }
                var pinnedVersion = versionId.HasValue ? await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(
                    v => v.Id == versionId.Value && v.ProjectId == row.ProjectId && v.IsLocked && v.LockedAtUtc != null, ct) : null;
                if (type != "INITIAL" && pinnedVersion is null) return InvalidHistory();
                results.Add(new(a.Id, row.ProjectId, row.CurrentTitle, row.StartupName, kind, a.OccurredAtUtc,
                    type, stage, revision, pinnedVersion?.VersionNumber, pinnedVersion?.Title));
            }
            await tx.CommitAsync(ct);
            return Results.Ok(new AinehEvaluationHistoryPage(results, rows.Count > size));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or OverflowException
            || ex is Npgsql.PostgresException { SqlState: "22P02" })
        {
            return InvalidHistory();
        }
    }

    private static IResult InvalidHistory() => Results.Conflict(new { code = "evaluation_history_invalid" });
}
