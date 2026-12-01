using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ReportArtifactIntakeOptions(int MaxBytes);
public sealed record ReportArtifactIntakeResult(string Code, ReportArtifactKey? Artifact = null);

// Staging bytes is not report submission, evidence verification, or performance approval.
// All authority and plan checks are repeated under the transaction before the write.
public sealed class StartupReportArtifactIntake(MoonDbContext db, IReportArtifactStore store)
{
    public async Task<ReportArtifactIntakeResult> StoreAsync(ClaimsPrincipal caller, ReportIdentity identity,
        Guid reportId, ReadOnlyMemory<byte> content, CancellationToken ct = default, ReportArtifactKind kind = ReportArtifactKind.PrivateReport)
    {
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty || content.IsEmpty || kind is not (ReportArtifactKind.PrivateReport or ReportArtifactKind.StageEvidence or ReportArtifactKind.FinalReportEvidence))
            return new("invalid_report_artifact");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, identity.ProjectId, ct))
            return new("report_authority_required");
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == identity.ProjectId, ct);
        if (project is null || project.Status != ProjectStatuses.Published || project.PublishedAtUtc is null)
            return new("project_not_published");
        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.ProjectId == project.Id
            && v.VersionNumber == project.CurrentVersionNumber, ct);
        var redesign = await ShortfallRedesignCommands.ReadAsync(db, project.Id, ct);
        if (redesign.Code != "ok") return new(redesign.Code);
        if (redesign.Last?.Kind == ShortfallRedesignCommands.Approved)
            version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v => v.ProjectId == project.Id
                && v.Id == redesign.Last.VersionId, ct);
        if (version is null || version.Id != identity.ApprovedVersionId || !version.IsLocked || version.LockedAtUtc is null)
            return new("approved_plan_changed");
        var plan = CompleteProjectPlan.BuildReview(version);
        if (!plan.StructurallyComplete || plan.PlanDigest != identity.PlanDigest
            || (identity.StageSequence is int stage && (plan.Stages is null || !plan.Stages.Any(s => s.Number == stage))))
            return new("approved_plan_changed");
        if (kind == ReportArtifactKind.StageEvidence && (identity.StageSequence is null || !plan.StageEvidenceRequirementsComplete))
            return new("stage_evidence_requirements_unavailable");
        if (kind == ReportArtifactKind.FinalReportEvidence)
        {
            if (identity.StageSequence is not null) return new("invalid_report_artifact");
            if (await FinalReportEvidenceManifest.GetApprovedStagesAsync(identity, version, db, store, ct) is null)
                return new("all_approved_stages_must_be_complete");
        }
        var projectKey = project.Id.ToString();
        if (await db.AuditEvents.AsNoTracking().AnyAsync(a => a.SubjectType == "project" && a.SubjectId == projectKey
            && (a.Action == "execution.project.stopped" || a.Action == "execution.operational_closed"), ct))
            return new("report_lifecycle_closed");
        var starts = await db.AuditEvents.AsNoTracking().Where(a => a.SubjectType == "project" && a.SubjectId == projectKey
            && a.Action == "execution.start.authorized").Take(2).ToListAsync(ct);
        if (starts.Count != 1 || starts[0].ProjectId != projectKey || starts[0].OrganizationId != project.OrganizationId.ToString()
            || !RecordedReportCommands.MatchesStart(starts[0], identity))
            return new("start_authorization_not_verified");
        var bytes = content.ToArray();
        var key = new ReportArtifactKey(identity, reportId, kind,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
        await store.PutAsync(key, bytes, ct);
        await tx.CommitAsync(ct);
        return new("stored_draft", key);
    }
}

public static class ReportArtifactIntakeEndpoints
{
    public static void MapReportArtifactIntakeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/startup-panel/projects/{projectId:guid}/report-artifacts/{reportId:guid}", UploadAsync)
            .RequireAuthorization();
    }

    public static async Task<IResult> UploadAsync(Guid projectId, Guid reportId, Guid approvedVersionId,
        string planDigest, int? stageSequence, ClaimsPrincipal caller, HttpContext context, MoonDbContext db,
        CancellationToken ct, bool evidence = false, bool finalEvidence = false)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = new ReportIdentity(projectId, approvedVersionId, planDigest, stageSequence);
        if (evidence && finalEvidence) return Results.BadRequest(new { code = "invalid_report_artifact" });
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty)
            return Results.BadRequest(new { code = "invalid_report_artifact" });

        // Authorize before reading the request; do not hold DB locks during upload.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, projectId, ct))
                return Results.Forbid();
        }

        var stores = context.RequestServices.GetServices<IReportArtifactStore>().Take(2).ToArray();
        var limits = context.RequestServices.GetServices<ReportArtifactIntakeOptions>().Take(2).ToArray();
        if (stores.Length != 1 || limits.Length != 1 || limits[0].MaxBytes <= 0)
            return Results.Json(new { code = "report_artifact_storage_unavailable" }, statusCode: 503);
        if (!string.Equals(context.Request.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(415);
        var max = limits[0].MaxBytes;
        if (context.Request.ContentLength > max) return Results.StatusCode(413);
        using var body = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var count = await context.Request.Body.ReadAsync(buffer.AsMemory(), ct);
            if (count == 0) break;
            if (count > max - body.Length) return Results.StatusCode(413);
            await body.WriteAsync(buffer.AsMemory(0, count), ct);
        }
        if (body.Length == 0) return Results.BadRequest(new { code = "invalid_report_artifact" });
        try
        {
            var result = await new StartupReportArtifactIntake(db, stores[0]).StoreAsync(
                caller, identity, reportId, body.ToArray(), ct, finalEvidence ? ReportArtifactKind.FinalReportEvidence : evidence ? ReportArtifactKind.StageEvidence : ReportArtifactKind.PrivateReport);
            return result.Code switch
            {
                "stored_draft" => Results.Ok(result),
                "report_authority_required" => Results.Forbid(),
                "invalid_report_artifact" => Results.BadRequest(result),
                _ => Results.Conflict(result)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { code = "report_artifact_storage_unavailable" }, statusCode: 503);
        }
    }
}
