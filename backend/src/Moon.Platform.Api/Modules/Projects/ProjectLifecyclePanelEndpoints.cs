using System.Security.Cryptography;
using System.Text;
using Moon.Platform.Api.Common.Auditing;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProjectReportHistoryEntry(int Revision, string Status, string? RejectionReason);

public sealed record ProjectLifecycleReport(int? Stage, string Status, int Revision = 0, Guid? ReportId = null,
    string? ReportDigest = null, bool CanSubmit = false, bool CanApprove = false, bool CanReject = false, bool CanUploadArtifact = false, bool CanDownloadArtifact = false, string? RejectionReason = null, bool CanPreparePublicDraft = false, ProposedStageTerms? StageTerms = null, string? EvidenceManifestDigest = null, bool CanRecordStageFindings = false, bool CanRecordFinalFindings = false,
    IReadOnlyList<ProjectReportHistoryEntry>? History = null,
    bool CanRequestRelease = false, DateTimeOffset? ReleaseRequestedAtUtc = null);
public sealed record ProjectReportSubmission(Guid VersionId, string PlanDigest, int? Stage, Guid ReportId,
    string ReportDigest, int ExpectedRevision, Guid CommandId, StageEvidenceSubmission? StageEvidence = null,
    FinalReportEvidenceSubmission? FinalReportEvidence = null);
public sealed record ProjectReportReview(Guid VersionId, string PlanDigest, int? Stage, Guid ReportId,
    string ReportDigest, int ExpectedRevision, Guid CommandId, bool Approve, string? RejectionReason, StageApprovalSelection? StageApproval = null, FinalApprovalSelection? FinalApproval = null);
public sealed record PrepareReportPublicDraft(Guid VersionId, string PlanDigest, int? Stage, string ReportDigest,
    int ExpectedRevision, Guid CommandId, string Text);
public sealed record PreparedReportPublicDraft(ReportIdentity Identity, Guid ReportId, string ReportDigest,
    int Revision, string PublicDigest);
public sealed record RecordStageFindings(Guid VersionId, string PlanDigest, int Stage, string ReportDigest,
    int ExpectedRevision, string ManifestDigest, Guid CommandId, bool? EvidenceComplete,
    bool? ObligationsFulfilled, bool? KpisAchieved, string EvidenceFinding, string ObligationFinding, string KpiFinding);
public sealed record StageFindingsReceipt(ReportIdentity Identity, Guid ReportId, string ReportDigest,
    int Revision, Guid SubmissionEventId, string ManifestDigest, Guid FindingId, string ReviewerSubject,
    bool EvidenceComplete, bool ObligationsFulfilled, bool KpisAchieved,
    string EvidenceFinding, string ObligationFinding, string KpiFinding);
public sealed record StartProjectFromPanel(Guid VersionId, string PlanDigest, Guid AssociationId, DateOnly OfficialStartDate, Guid CommandId);
public sealed record StopProjectFromPanel(Guid VersionId, string PlanDigest, Guid AssociationId, string Reason, Guid CommandId,
    string? PublicNotice = null, bool PrivacyReviewed = false);
public sealed record ProjectExecutionActions(Guid VersionId, string PlanDigest, Guid AssociationId, bool CanStart, bool CanStop);
public sealed record ProjectLifecycleView(Guid ProjectId, string Title, string Status, string FundingStatus, string? ReceivingOrganization,
    DateTimeOffset? StartedAtUtc, DateTimeOffset? StoppedAtUtc, DateTimeOffset? CompletedAtUtc,
    IReadOnlyList<ProjectLifecycleReport> Reports, Guid? ReportVersionId = null, string? ReportPlanDigest = null, ProjectExecutionActions? ExecutionActions = null,
    string PublicationStatus = "not_queued", DateTimeOffset? PublishedAtUtc = null);
public sealed record AinehFollowupItem(Guid ProjectId, string Title, string StartupName);
public sealed record AinehFollowupPage(IReadOnlyList<AinehFollowupItem> Items, bool HasNextPage);

public static class ProjectLifecyclePanelEndpoints
{
    private const string StartAction = "execution.start.authorized";
    private const string StopAction = "execution.project.stopped";
    private const string CloseAction = "execution.operational_closed";
    private const string ReportAction = "execution.report.recorded";
    private const int PageSize = 25;

    public static void MapProjectLifecyclePanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/lifecycle", ReadStartupAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-followup/{projectId:guid}", ReadAinehAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapGet("/api/v1/creative-house/project-followup", ListAinehAsync).RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapGet("/api/v1/creative-house/project-followup/{projectId:guid}/residual-delegations",
            AinehResidualSelectionEndpoints.ListAsync).RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/residual-delegations",
            AinehResidualSelectionEndpoints.SelectAsync).RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/start", StartAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/stop", StopAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/reports/{reportId:guid}/final-findings", RecordFinalFindingsAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/reports/{reportId:guid}/stage-findings", RecordStageFindingsAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/reports/{reportId:guid}/public-draft", PreparePublicDraftAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapGet("/api/v1/creative-house/project-followup/{projectId:guid}/reports/{reportId:guid}/artifact", DownloadReportAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/startup-panel/projects/{projectId:guid}/reports", SubmitReportAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/reports/{reportId:guid}/release-request",
            AinehStageReleaseRequests.RegisterAsync).RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/reports/review", ReviewReportAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
    }

    public static async Task<IResult> ReadStartupAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, projectId, ct))
            return Results.Forbid();
        return await ReadAsync(db, projectId, true, caller, Admission<IRecordedReportAdmission>(context), false, false, PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
    }

    public static async Task<IResult> ReadAinehAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(caller), ct);
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        return await ReadAsync(db, projectId, false, caller, Admission<IRecordedReportAdmission>(context),
            Admission<IProjectStartAdmission>(context) is not null, Admission<IProjectStoppageAdmission>(context) is not null,
            PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
    }

    public static async Task<IResult> StartAsync(Guid projectId, StartProjectFromPanel input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        var admission = Admission<IProjectStartAdmission>(context);
        if (admission is null) return EvidenceUnavailable("start_evidence_unavailable");
        var result = await new ProjectStartAuthorizationCommands(db, admission).ExecuteAsync(caller,
            new(projectId, input.VersionId, input.PlanDigest, input.AssociationId, input.OfficialStartDate, input.CommandId), ct);
        return ExecutionResult(result.Code, "invalid_start_command");
    }

    public static async Task<IResult> StopAsync(Guid projectId, StopProjectFromPanel input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        var admission = Admission<IProjectStoppageAdmission>(context);
        if (admission is null) return EvidenceUnavailable("stoppage_evidence_unavailable");
        var result = await new ProjectStoppageCommands(db, admission).ExecuteAsync(caller,
            new(projectId, input.VersionId, input.PlanDigest, input.AssociationId, input.Reason, input.CommandId,
                input.PublicNotice, input.PrivacyReviewed), ct);
        return ExecutionResult(result.Code, "invalid_stop_command");
    }

    private static IResult EvidenceUnavailable(string code) =>
        Results.Json(new { code }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult ExecutionResult(string code, string invalidCode) => code switch
    {
        "applied" => Results.Ok(new { code }),
        "aineh_authority_required" => Results.Forbid(),
        "project_not_found" => Results.NotFound(new { code }),
        _ when code == invalidCode => Results.BadRequest(new { code }),
        _ => Results.Conflict(new { code }),
    };

    public static Task<IResult> SubmitReportAsync(Guid projectId, ProjectReportSubmission input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct) =>
        ExecuteReportAsync(new(new(projectId, input.VersionId, input.PlanDigest, input.Stage),
            ApprovedReportingBoundary.Submitted, input.ReportId, input.ReportDigest, input.ExpectedRevision, input.CommandId,
            StageEvidence: input.StageEvidence, FinalReportEvidence: input.FinalReportEvidence),
            SystemRoles.Startup, caller, context, db, ct);

    public static Task<IResult> ReviewReportAsync(Guid projectId, ProjectReportReview input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct) =>
        ExecuteReportAsync(new(new(projectId, input.VersionId, input.PlanDigest, input.Stage),
            input.Approve ? ApprovedReportingBoundary.Approved : ApprovedReportingBoundary.Rejected,
            input.ReportId, input.ReportDigest, input.ExpectedRevision, input.CommandId, input.RejectionReason, StageApproval: input.StageApproval, FinalApproval: input.FinalApproval),
            SystemRoles.ProductOwner, caller, context, db, ct);

    public static async Task<IResult> DownloadReportAsync(Guid projectId, Guid reportId, Guid approvedVersionId,
        string planDigest, int? stageSequence, string reportDigest, int revision, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct, bool manifest = false, string? evidenceDigest = null)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        var identity = new ReportIdentity(projectId, approvedVersionId, planDigest, stageSequence);
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty
            || !ApprovedReportingBoundary.ValidDigest(reportDigest) || revision < 1)
            return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var authority = new ScopedCapabilityService(db);
        var allowed = stageSequence is null
            ? await authority.AuthorizeAinehAsync(caller, "project.final_report.approve", ct)
            : await authority.AuthorizeAinehAsync(caller, "stage.report.review", ct)
                || await authority.AuthorizeAinehAsync(caller, "stage.performance.approve", ct);
        if (!allowed) return Results.Forbid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var viewResult = await ReadAsync(db, projectId, false, caller, Admission<IRecordedReportAdmission>(context),
            false, false, PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
        if (viewResult is not IValueHttpResult { Value: ProjectLifecycleView view }
            || view.ReportVersionId != approvedVersionId || view.ReportPlanDigest != planDigest
            || !view.Reports.Any(row => row.Stage == stageSequence && row.CanDownloadArtifact
                && row.Revision == revision && row.ReportId == reportId && row.ReportDigest == reportDigest))
            return Results.Conflict(new { code = "report_revision_changed" });
        var store = Admission<IReportArtifactStore>(context);
        if (store is null) return EvidenceUnavailable("report_evidence_unavailable");
        try
        {
            var bytes = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.PrivateReport, reportDigest), ct);
            if (!manifest && evidenceDigest is null)
                return Results.File(bytes, "application/octet-stream", $"report-{reportId:N}.bin");
            var row = view.Reports.Single(x => x.Stage == stageSequence);
            if (row.EvidenceManifestDigest is not string manifestDigest || (manifest && evidenceDigest is not null))
                return Results.Conflict(new { code = "report_evidence_unavailable" });
            if (stageSequence is null)
            {
                if (row.StageTerms is not null) return Results.Conflict(new { code = "final_report_evidence_unavailable" });
                var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                    v.ProjectId == projectId && v.Id == approvedVersionId, ct);
                if (version is null) return Results.Conflict(new { code = "approved_plan_changed" });
                var approvedStages = await FinalReportEvidenceManifest.GetApprovedStagesAsync(identity, version, db, store, ct);
                var manifestBytes = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.FinalReportEvidenceManifest, manifestDigest), ct);
                var recorded = JsonSerializer.Deserialize<FinalReportEvidenceManifest>(manifestBytes);
                if (recorded is null || approvedStages is null || !recorded.Matches(identity, reportId, reportDigest, revision, approvedStages))
                    return Results.Conflict(new { code = "final_report_evidence_unavailable" });
                if (manifest) return Results.Ok(recorded);
                if (!ApprovedReportingBoundary.ValidDigest(evidenceDigest) || !recorded.AttachmentDigests.Contains(evidenceDigest!))
                    return Results.NotFound();
                var evidence = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.FinalReportEvidence, evidenceDigest!), ct);
                return Results.File(evidence, "application/octet-stream", $"final-evidence-{evidenceDigest}.bin");
            }
            if (row.StageTerms is not { } terms) return Results.Conflict(new { code = "stage_evidence_unavailable" });
            var stageBytes = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.StageEvidenceManifest, manifestDigest), ct);
            var stageManifest = JsonSerializer.Deserialize<StageEvidenceManifest>(stageBytes);
            if (stageManifest is null || !stageManifest.Matches(identity, reportId, reportDigest, revision, terms))
                return Results.Conflict(new { code = "stage_evidence_unavailable" });
            if (manifest) return Results.Ok(stageManifest);
            if (!ApprovedReportingBoundary.ValidDigest(evidenceDigest) || !stageManifest.AttachmentDigests.Contains(evidenceDigest!))
                return Results.NotFound();
            var stageEvidence = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.StageEvidence, evidenceDigest!), ct);
            return Results.File(stageEvidence, "application/octet-stream", $"evidence-{evidenceDigest}.bin");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return EvidenceUnavailable("report_evidence_unavailable");
        }
    }

    public const string StageFindingsAction = "execution.report.stage_findings_recorded";

    // Human findings are recorded independently of the performance approval command.
    public static async Task<IResult> RecordStageFindingsAsync(Guid projectId, Guid reportId, RecordStageFindings input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = new ReportIdentity(projectId, input.VersionId, input.PlanDigest, input.Stage);
        static bool ValidFinding(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 8000;
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty
            || input.CommandId == Guid.Empty || input.ExpectedRevision < 1
            || !ApprovedReportingBoundary.ValidDigest(input.ReportDigest)
            || !ApprovedReportingBoundary.ValidDigest(input.ManifestDigest)
            || input.EvidenceComplete is null || input.ObligationsFulfilled is null || input.KpisAchieved is null
            || !ValidFinding(input.EvidenceFinding) || !ValidFinding(input.ObligationFinding) || !ValidFinding(input.KpiFinding))
            return Results.BadRequest(new { code = "invalid_stage_findings" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller, "stage.performance.approve", ct))
            return Results.Forbid();
        var store = Admission<IReportArtifactStore>(context);
        if (store is null || !ArtifactIntakeAvailable(context)) return EvidenceUnavailable("report_evidence_unavailable");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var viewResult = await ReadAsync(db, projectId, false, caller, Admission<IRecordedReportAdmission>(context),
            false, false, PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
        if (viewResult is not IValueHttpResult { Value: ProjectLifecycleView view }
            || view.ReportVersionId != input.VersionId || view.ReportPlanDigest != input.PlanDigest)
            return Results.Conflict(new { code = "report_revision_changed" });
        var row = view.Reports.SingleOrDefault(x => x.Stage == input.Stage);
        if (row is not { CanRecordStageFindings: true, StageTerms: not null }
            || row.Revision != input.ExpectedRevision || row.ReportId != reportId || row.ReportDigest != input.ReportDigest
            || row.EvidenceManifestDigest != input.ManifestDigest)
            return Results.Conflict(new { code = "report_revision_changed" });
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId, ct);
        var projectKey = projectId.ToString("D");
        var orgKey = project.OrganizationId.ToString("D");
        var scope = projectKey + ":" + input.Stage.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var subject = caller.FindFirstValue("sub")!;
        var correlation = input.CommandId.ToString("D");
        try
        {
            var history = await db.AuditEvents.AsNoTracking().Where(a => a.SubjectType == "approved_report"
                && a.SubjectId == scope && a.Action == ReportAction).ToListAsync(ct);
            var events = new List<ApprovedReportEvent>();
            foreach (var audit in history)
            {
                var e = JsonSerializer.Deserialize<ApprovedReportEvent>(audit.AfterJson ?? "null");
                if (e is null || e.ActorSubject != audit.ActorSubject || audit.ProjectId != projectKey
                    || audit.OrganizationId != orgKey) return Results.Conflict(new { code = "report_history_invalid" });
                events.Add(e);
            }
            var state = ApprovedReportingBoundary.Replay(identity, events.OrderBy(e=>e.Revision));
            if (state.State != ApprovedReportingBoundary.Submitted || state.Revision != input.ExpectedRevision
                || state.ReportId != reportId || state.ReportDigest != input.ReportDigest)
                return Results.Conflict(new { code = "report_revision_changed" });
            var submitted = events.Single(e => e.EventId == state.LastEventId);
            if (submitted.EvidenceRef != StageEvidenceManifest.ReferencePrefix + input.ManifestDigest)
                return Results.Conflict(new { code = "stage_evidence_unavailable" });
            await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.PrivateReport, input.ReportDigest), ct);
            var manifestBytes = await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.StageEvidenceManifest, input.ManifestDigest), ct);
            var manifest = JsonSerializer.Deserialize<StageEvidenceManifest>(manifestBytes);
            if (manifest is null || manifest.SubmittedBy != submitted.ActorSubject
                || !manifest.Matches(identity, reportId, input.ReportDigest, input.ExpectedRevision, row.StageTerms))
                return Results.Conflict(new { code = "stage_evidence_unavailable" });
            foreach (var digest in manifest.AttachmentDigests)
                await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.StageEvidence, digest), ct);
            var receipt = new StageFindingsReceipt(identity, reportId, input.ReportDigest, input.ExpectedRevision,
                submitted.EventId, input.ManifestDigest, input.CommandId, subject,
                input.EvidenceComplete.Value, input.ObligationsFulfilled.Value, input.KpisAchieved.Value,
                input.EvidenceFinding.Trim(), input.ObligationFinding.Trim(), input.KpiFinding.Trim());
            var json = JsonSerializer.Serialize(receipt);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.report-command:" + correlation}, 0))", ct);
            var existing = await db.AuditEvents.AsNoTracking().Where(a=>a.CorrelationId==correlation).Take(2).ToListAsync(ct);
            if (existing.Count != 0)
            {
                if (existing.Count != 1 || existing[0].Action != StageFindingsAction || existing[0].ActorSubject != subject
                    || existing[0].SubjectType != "approved_report" || existing[0].SubjectId != scope
                    || existing[0].OrganizationId != orgKey || existing[0].ProjectId != projectKey
                    || JsonSerializer.Deserialize<StageFindingsReceipt>(existing[0].AfterJson ?? "null") != receipt)
                    return Results.Conflict(new { code = "command_already_recorded" });
            }
            else
                await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, StageFindingsAction,
                    "approved_report", scope, correlation, OrganizationId:orgKey, ProjectId:projectKey, AfterJson:json), ct);
            await tx.CommitAsync(ct);
            return Results.Ok(receipt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or InvalidOperationException or OverflowException)
        {
            return EvidenceUnavailable("report_evidence_unavailable");
        }
    }

    public static async Task<IResult> RecordFinalFindingsAsync(Guid projectId, Guid reportId, RecordFinalFindings input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = new ReportIdentity(projectId, input.VersionId, input.PlanDigest, null);
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty || input.CommandId == Guid.Empty
            || input.ExpectedRevision < 1 || !ApprovedReportingBoundary.ValidDigest(input.ReportDigest)
            || !ApprovedReportingBoundary.ValidDigest(input.ManifestDigest) || input.Findings?.Valid() != true)
            return Results.BadRequest(new { code = "invalid_final_findings" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller, "project.final_report.approve", ct))
            return Results.Forbid();
        var store = Admission<IReportArtifactStore>(context);
        if (store is null || !ArtifactIntakeAvailable(context)) return EvidenceUnavailable("report_evidence_unavailable");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var viewResult = await ReadAsync(db, projectId, false, caller, Admission<IRecordedReportAdmission>(context),
            false, false, PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
        if (viewResult is not IValueHttpResult { Value: ProjectLifecycleView view }
            || view.ReportVersionId != input.VersionId || view.ReportPlanDigest != input.PlanDigest
            || !view.Reports.Any(x=>x.Stage==null && x.CanRecordFinalFindings && x.Revision==input.ExpectedRevision
                && x.ReportId==reportId && x.ReportDigest==input.ReportDigest && x.EvidenceManifestDigest==input.ManifestDigest))
            return Results.Conflict(new { code = "report_revision_changed" });
        var subject = caller.FindFirstValue("sub")!;
        var correlation = input.CommandId.ToString("D");
        try
        {
            var verified = await FinalReportReview.VerifySubmissionAsync(identity, reportId, input.ReportDigest, input.ExpectedRevision, db, store, ct);
            if (verified is null || verified.ManifestDigest != input.ManifestDigest)
                return Results.Conflict(new { code = "final_report_evidence_unavailable" });
            var receipt = new FinalFindingsReceipt(identity, reportId, input.ReportDigest, input.ExpectedRevision,
                verified.Submission.EventId, input.ManifestDigest, input.CommandId, subject, input.Findings);
            var scope = projectId.ToString("D") + ":final";
            var projectKey = projectId.ToString("D");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.report-command:" + correlation}, 0))", ct);
            var existing = await db.AuditEvents.AsNoTracking().Where(a=>a.CorrelationId==correlation).Take(2).ToListAsync(ct);
            if (existing.Count != 0)
            {
                if (existing.Count != 1 || existing[0].Action != FinalReportReview.FindingsAction || existing[0].ActorSubject != subject
                    || existing[0].SubjectType != "approved_report" || existing[0].SubjectId != scope
                    || existing[0].OrganizationId != verified.OrganizationKey || existing[0].ProjectId != projectKey
                    || JsonSerializer.Deserialize<FinalFindingsReceipt>(existing[0].AfterJson ?? "null") != receipt)
                    return Results.Conflict(new { code = "command_already_recorded" });
            }
            else
                await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, FinalReportReview.FindingsAction,
                    "approved_report", scope, correlation, OrganizationId:verified.OrganizationKey, ProjectId:projectKey,
                    AfterJson:JsonSerializer.Serialize(receipt)), ct);
            await tx.CommitAsync(ct);
            return Results.Ok(receipt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or InvalidOperationException or OverflowException)
        {
            return EvidenceUnavailable("report_evidence_unavailable");
        }
    }

    // A candidate public text is private until separately approved and published.
    public static async Task<IResult> PreparePublicDraftAsync(Guid projectId, Guid reportId, PrepareReportPublicDraft input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = new ReportIdentity(projectId, input.VersionId, input.PlanDigest, input.Stage);
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || reportId == Guid.Empty
            || input.CommandId == Guid.Empty || input.ExpectedRevision < 1
            || !ApprovedReportingBoundary.ValidDigest(input.ReportDigest) || string.IsNullOrWhiteSpace(input.Text))
            return Results.BadRequest(new { code = "invalid_public_draft" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var authority = new ScopedCapabilityService(db);
        if (!await authority.AuthorizeAinehAsync(caller, input.Stage is null
            ? "project.final_report.approve" : "stage.performance.approve", ct))
            return Results.Forbid();
        var store = Admission<IReportArtifactStore>(context);
        var options = Admission<ReportArtifactIntakeOptions>(context);
        if (store is null || options is not { MaxBytes: > 0 }) return EvidenceUnavailable("report_evidence_unavailable");
        var encoding = new UTF8Encoding(false, true);
        byte[] bytes;
        try
        {
            if (encoding.GetByteCount(input.Text) > options.MaxBytes) return Results.StatusCode(413);
            bytes = encoding.GetBytes(input.Text);
        }
        catch (EncoderFallbackException) { return Results.BadRequest(new { code = "invalid_public_draft" }); }
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var viewResult = await ReadAsync(db, projectId, false, caller, Admission<IRecordedReportAdmission>(context),
            false, false, PublicationEnabled(context), ct, ArtifactIntakeAvailable(context));
        if (viewResult is not IValueHttpResult { Value: ProjectLifecycleView view }
            || view.ReportVersionId != input.VersionId || view.ReportPlanDigest != input.PlanDigest
            || !view.Reports.Any(row => row.Stage == input.Stage && row.CanPreparePublicDraft
                && row.Revision == input.ExpectedRevision && row.ReportId == reportId && row.ReportDigest == input.ReportDigest))
            return Results.Conflict(new { code = "report_revision_changed" });
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId, ct);
        var subject = caller.FindFirstValue("sub")!;
        var correlation = input.CommandId.ToString("D");
        var scope = projectId.ToString("D") + ":" + (input.Stage?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
        var receipt = new PreparedReportPublicDraft(identity, reportId, input.ReportDigest, input.ExpectedRevision,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var json = JsonSerializer.Serialize(receipt);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.report-command:" + correlation}, 0))", ct);
        var existing = await db.AuditEvents.AsNoTracking().Where(a => a.CorrelationId == correlation).Take(2).ToListAsync(ct);
        if (existing.Count != 0 && (existing.Count != 1 || existing[0].Action != "execution.report.public_draft_prepared"
            || existing[0].ActorSubject != subject || existing[0].SubjectType != "approved_report"
            || existing[0].SubjectId != scope || existing[0].ProjectId != projectId.ToString("D")
            || existing[0].OrganizationId != project.OrganizationId.ToString("D") || existing[0].AfterJson != json))
            return Results.Conflict(new { code = "command_already_recorded" });
        try
        {
            await store.ReadVerifiedAsync(new(identity, reportId, ReportArtifactKind.PrivateReport, input.ReportDigest), ct);
            var key = new ReportArtifactKey(identity, reportId, ReportArtifactKind.PublicRepresentation, receipt.PublicDigest);
            if (existing.Count == 0)
            {
                await store.PutAsync(key, bytes, ct);
                await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, "execution.report.public_draft_prepared",
                    "approved_report", scope, correlation, OrganizationId: project.OrganizationId.ToString("D"),
                    ProjectId: projectId.ToString("D"), AfterJson: json), ct);
            }
            else await store.ReadVerifiedAsync(key, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(receipt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return EvidenceUnavailable("report_evidence_unavailable");
        }
    }

    private static bool ArtifactIntakeAvailable(HttpContext context) =>
        Admission<IReportArtifactStore>(context) is not null
        && Admission<ReportArtifactIntakeOptions>(context) is { MaxBytes: > 0 };

    private static bool PublicationEnabled(HttpContext context) =>
        context.RequestServices?.GetService<IConfiguration>()?.GetValue<bool>("Projects:AutomaticPublicationEnabled") == true;

    private static T? Admission<T>(HttpContext context) where T : class
    {
        var providers = context.RequestServices?.GetServices<T>().Take(2).ToArray();
        return providers is { Length: 1 } ? providers[0] : null;
    }

    private static async Task<IResult> ExecuteReportAsync(RecordReportCommand command, string role, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (role == SystemRoles.ProductOwner
            ? !await AinehWorkspaceAdmission.CanReadProjectFollowupAsync(db, caller, ct)
            : caller.Identity?.IsAuthenticated != true || !caller.HasClaim("roles", role))
            return Results.Forbid();
        var admission = Admission<IRecordedReportAdmission>(context);
        if (admission is null || !admission.Supports(command.Kind)
            || (command.Kind == ApprovedReportingBoundary.Approved && !admission.SupportsApproval(command.Identity.StageSequence)))
            return Results.Json(new { code = "report_evidence_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);

        var result = await new RecordedReportCommands(db, admission).ExecuteAsync(caller, command, ct);
        var body = new { result.Code };
        return result.Code switch
        {
            "applied" => Results.Ok(body),
            "report_authority_required" => Results.Forbid(),
            "invalid_report_command" or "invalid_rejection_reason" => Results.BadRequest(body),
            _ => Results.Conflict(body),
        };
    }

    public static async Task<IResult> ListAinehAsync(int? page, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var number = page ?? 1;
        if (number < 1 || number > int.MaxValue / PageSize)
            return Results.BadRequest(new { code = "invalid_page" });
        await using var transaction = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(caller), ct);
        if (!await CanReadAinehAsync(db, caller, ct)) return Results.Forbid();
        var projects = await (from project in db.Projects.AsNoTracking()
            join startup in db.Organizations.AsNoTracking() on project.OrganizationId equals startup.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Number = project.CurrentVersionNumber }
                equals new { version.ProjectId, Number = version.VersionNumber }
            where startup.Type == "startup" && project.SubmittedAtUtc != null
                && (project.Status == ProjectStatuses.Approved || project.Status == ProjectStatuses.Published
                    || project.Status == ProjectStatuses.Rejected)
            orderby project.SubmittedAtUtc descending, project.Id descending
            select new AinehFollowupItem(project.Id, version.Title, startup.Name))
            .Skip((number - 1) * PageSize).Take(PageSize + 1).ToListAsync(ct);
        return Results.Ok(new AinehFollowupPage(projects.Take(PageSize).ToArray(), projects.Count > PageSize));
    }

    private static async Task<bool> CanReadAinehAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct) =>
        await AinehWorkspaceAdmission.CanReadProjectFollowupAsync(db, caller, ct);

    private static async Task<IResult> ReadAsync(MoonDbContext db, Guid projectId, bool includeDraft,
        ClaimsPrincipal caller, IRecordedReportAdmission? admission, bool startAdmissionAvailable, bool stopAdmissionAvailable, bool publicationEnabled, CancellationToken ct, bool artifactIntakeAvailable = false)
    {
        var project = await (
            from p in db.Projects.AsNoTracking()
            join startup in db.Organizations.AsNoTracking() on p.OrganizationId equals startup.Id
            where p.Id == projectId && startup.Type == "startup"
            select p).SingleOrDefaultAsync(ct);
        if (project is null || (!includeDraft && (project.Status == ProjectStatuses.Draft || project.SubmittedAtUtc is null)))
            return Results.NotFound();
        var version = await db.ProjectVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.VersionNumber == project.CurrentVersionNumber, ct);
        if (version is null) return Results.NotFound();

        var key = projectId.ToString("D");
        var lifecycle = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key
            && (x.Action == StartAction || x.Action == StopAction || x.Action == CloseAction
                || x.Action == ReportAction || x.Action == DirectFundingClosure.Action
                || x.Action == AinehStageReleaseRequests.Action
                || x.Action == ApprovedProjectPublication.RequestedAction || x.Action == ApprovedProjectPublication.CompletedAction)).ToListAsync(ct);
        var projectEvents = lifecycle.Where(x => x.SubjectType == "project" && x.SubjectId == key
            && x.OrganizationId == project.OrganizationId.ToString("D")).ToArray();
        var started = projectEvents.Where(x => x.Action == StartAction).ToArray();
        var stopped = projectEvents.Where(x => x.Action == StopAction).ToArray();
        var completed = projectEvents.Where(x => x.Action == CloseAction).ToArray();
        var uncertain = started.Length > 1 || stopped.Length > 1 || completed.Length > 1
            || (stopped.Length > 0 && completed.Length > 0);
        var state = uncertain ? "requires_review" : stopped.Length == 1 ? "stopped"
            : completed.Length == 1 ? "operationally_closed" : started.Length == 1 ? "started" : project.Status;
        var funding = "not_closed";
        if (lifecycle.Any(x => x.Action == DirectFundingClosure.Action))
        {
            var closure = await DirectFundingClosure.ReadCurrentAsync(db, projectId, ct);
            funding = closure.Code == "already_closed" ? closure.Closure?.Outcome ?? "requires_review" : "requires_review";
        }

        // Aineh can approve a shortfall redesign without changing the initial project version pointer.
        var redesign = await ShortfallRedesignCommands.ReadAsync(db, projectId, ct);
        var approvedRedesign = redesign.Last?.Kind == ShortfallRedesignCommands.Approved ? redesign.Last : null;
        var executionVersion = approvedRedesign is null ? version : await db.ProjectVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.Id == approvedRedesign.VersionId, ct);
        var receiver = await (from assignment in db.ProjectReceivingOrganizations.AsNoTracking()
            join organization in db.Organizations.AsNoTracking() on assignment.RegisteredOrganizationId equals organization.Id
            where assignment.ProjectId == projectId
            select new { organization.Name, assignment.AssociationId, assignment.RegisteredOrganizationId }).SingleOrDefaultAsync(ct);
        var reports = new List<ProjectLifecycleReport>();
        var reportActionsAvailable = state == "started";
        var scopeAuthority = new ScopedCapabilityService(db);
        var approveStage = reportActionsAvailable && !includeDraft
            && await scopeAuthority.AuthorizeAinehAsync(caller, "stage.performance.approve", ct);
        var rejectStage = reportActionsAvailable && !includeDraft
            && await scopeAuthority.AuthorizeAinehAsync(caller, "stage.report.review", ct);
        var reviewFinal = reportActionsAvailable && !includeDraft
            && await scopeAuthority.AuthorizeAinehAsync(caller, "project.final_report.approve", ct);
        if (redesign.Code != "ok" || executionVersion is null)
            state = "requires_review";
        var plan = executionVersion is null ? null : CompleteProjectPlan.BuildReview(executionVersion);
        if (redesign.Code == "ok" && executionVersion is { IsLocked: true }
            && plan is { StructurallyComplete: true, PlanDigest: not null, Stages: not null }
            && (approvedRedesign is null || approvedRedesign.PlanDigest == plan.PlanDigest))
        {
            foreach (var stage in plan.Stages.Select(x => (int?)x.Number).Append(null))
            {
                var identity = new ReportIdentity(projectId, executionVersion.Id, plan.PlanDigest, stage);
                var scope = key + ":" + (stage?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
                var history = lifecycle.Where(x => x.Action == ReportAction && x.SubjectType == "approved_report" && x.SubjectId == scope);
                var events = new List<ApprovedReportEvent>();
                try
                {
                    foreach (var row in history)
                    {
                        var report = JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson ?? "null");
                        if (report?.Identity is null || report.ActorSubject != row.ActorSubject
                            || row.OrganizationId != project.OrganizationId.ToString("D"))
                            throw new InvalidOperationException("Invalid recorded report.");
                        if (report.Identity.ApprovedVersionId == executionVersion.Id)
                            events.Add(report);
                    }
                    var orderedEvents = events.OrderBy(x => x.Revision).ToArray();
                    var reportState = ApprovedReportingBoundary.Replay(identity, orderedEvents);
                    var pendingReview = reportState.State == ApprovedReportingBoundary.Submitted;
                    var canSubmit = reportActionsAvailable && state == "started" && admission?.Supports(ApprovedReportingBoundary.Submitted) == true && includeDraft
                        && (reportState.State == ApprovedReportingBoundary.Empty || reportState.State == ApprovedReportingBoundary.Rejected);
                    var canUpload = artifactIntakeAvailable && includeDraft && state == "started"
                        && executionVersion.LockedAtUtc is not null && project.Status == ProjectStatuses.Published
                        && project.PublishedAtUtc is not null && started.Length == 1
                        && RecordedReportCommands.MatchesStart(started[0], identity)
                        && (reportState.State == ApprovedReportingBoundary.Empty || reportState.State == ApprovedReportingBoundary.Rejected);
                    var canApprove = state == "started" && pendingReview && admission?.SupportsApproval(stage) == true && (stage is null ? reviewFinal : approveStage);
                    var canReject = state == "started" && pendingReview && admission?.Supports(ApprovedReportingBoundary.Rejected) == true && (stage is null ? reviewFinal : rejectStage);
                    var canDownload = state == "started" && pendingReview && !includeDraft && artifactIntakeAvailable
                        && (stage is null ? reviewFinal : approveStage || rejectStage);
                    var canPrepare = canDownload && (stage is null ? reviewFinal : approveStage);
                    var submitted = events.LastOrDefault(e => e.Kind == ApprovedReportingBoundary.Submitted && e.ReportId == reportState.ReportId);
                    var manifestPrefix = stage is null ? FinalReportEvidenceManifest.ReferencePrefix : StageEvidenceManifest.ReferencePrefix;
                    var manifestDigest = submitted is not null && submitted.EvidenceRef.StartsWith(manifestPrefix, StringComparison.Ordinal)
                        ? submitted.EvidenceRef[manifestPrefix.Length..] : null;
                    var terms = stage is int stageNumber ? plan.Stages.Single(x=>x.Number==stageNumber) : null;
                    if (admission is StoredReportDraftAdmission)
                        canApprove = canApprove && canPrepare && (stage is null || terms?.RequiredEvidence is not null)
                            && ApprovedReportingBoundary.ValidDigest(manifestDigest);
                    DateTimeOffset? releaseRequestedAt = null;
                    var canRequestRelease = false;
                    if (!includeDraft && receiver is not null && stage is int sequence
                        && reportState.State is ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published)
                    {
                        var approval = orderedEvents.Single(x => x.Kind == ApprovedReportingBoundary.Approved);
                        releaseRequestedAt = AinehStageReleaseRequests.RecordedAt(lifecycle, projectId,
                            new(approval.ReportId, executionVersion.Id, sequence, approval.EventId,
                                receiver.AssociationId, receiver.RegisteredOrganizationId));
                        canRequestRelease = state == "started" && approveStage && artifactIntakeAvailable
                            && releaseRequestedAt is null;
                    }
                    reports.Add(new(stage, reportState.State, reportState.Revision,
                        canApprove || canReject || canDownload || canRequestRelease ? reportState.ReportId : null,
                        canApprove || canReject || canDownload ? reportState.ReportDigest : null, canSubmit, canApprove, canReject, canUpload, canDownload,
                        includeDraft && reportState.State == ApprovedReportingBoundary.Rejected ? events.MaxBy(e=>e.Revision)?.RejectionReason : null, canPrepare, terms,
                        canDownload && ApprovedReportingBoundary.ValidDigest(manifestDigest) ? manifestDigest : null,
                        canPrepare && stage is not null && terms?.RequiredEvidence is not null && ApprovedReportingBoundary.ValidDigest(manifestDigest),
                        canPrepare && stage is null && ApprovedReportingBoundary.ValidDigest(manifestDigest),
                        orderedEvents.Select(e => new ProjectReportHistoryEntry(e.Revision, e.Kind,
                            includeDraft ? e.RejectionReason : null)).ToArray(),
                        canRequestRelease, releaseRequestedAt));
                }
                catch (Exception e) when (e is InvalidOperationException or JsonException or OverflowException)
                {
                    reports.Add(new(stage, "requires_review"));
                }
            }
        }

        ProjectExecutionActions? executionActions = null;
        if (!includeDraft && project.Status == ProjectStatuses.Published && !uncertain && !stopped.Any() && !completed.Any()
            && redesign.Code == "ok" && executionVersion is { IsLocked: true } && executionVersion.LockedAtUtc is not null
            && plan is { StructurallyComplete: true, PlanDigest: not null } && receiver is not null
            && (approvedRedesign is null || approvedRedesign.PlanDigest == plan.PlanDigest))
        {
            var canStart = startAdmissionAvailable && started.Length == 0
                && ApprovedExecutionSchedule.ReadApprovedTerms(plan.Stages) is not null
                && (funding == DirectFundingClosure.Full || (funding == DirectFundingClosure.Shortfall && approvedRedesign is not null))
                && await scopeAuthority.AuthorizeAinehAsync(caller, "project.start.authorize", ct);
            var canStop = stopAdmissionAvailable && await scopeAuthority.AuthorizeAinehAsync(caller, "project.stop", ct);
            if (canStart || canStop)
                executionActions = new(executionVersion.Id, plan.PlanDigest, receiver.AssociationId, canStart, canStop);
        }

        var requests = projectEvents.Where(x => x.Action == ApprovedProjectPublication.RequestedAction).ToArray();
        var publications = projectEvents.Where(x => x.Action == ApprovedProjectPublication.CompletedAction).ToArray();
        var publication = project.Status switch
        {
            ProjectStatuses.Published when project.PublishedBySubject == ApprovedProjectPublication.SystemActor
                && project.PublishedAtUtc.HasValue && publications.Length == 1 && requests.Length == 1
                && publications[0].ActorSubject == ApprovedProjectPublication.SystemActor
                && publications[0].CorrelationId == requests[0].CorrelationId => "published",
            ProjectStatuses.Published when publications.Length == 0 && requests.Length == 0
                && project.PublishedAtUtc.HasValue && project.PublishedBySubject != ApprovedProjectPublication.SystemActor => "published",
            ProjectStatuses.Approved when requests.Length == 1 && publications.Length == 0
                => publicationEnabled ? "queued" : "awaiting_activation",
            _ when project.Status is ProjectStatuses.Approved or ProjectStatuses.Published || requests.Length > 0 || publications.Length > 0
                => "requires_review",
            _ => "not_queued",
        };

        return Results.Ok(new ProjectLifecycleView(projectId, executionVersion?.Title ?? version.Title, state, funding, receiver?.Name,
            started.Length == 1 ? started[0].OccurredAtUtc : null, stopped.Length == 1 ? stopped[0].OccurredAtUtc : null,
            completed.Length == 1 ? completed[0].OccurredAtUtc : null, reports,
            reports.Any(x => x.CanSubmit || x.CanApprove || x.CanReject || x.CanUploadArtifact || x.CanDownloadArtifact) ? executionVersion?.Id : null,
            reports.Any(x => x.CanSubmit || x.CanApprove || x.CanReject || x.CanUploadArtifact || x.CanDownloadArtifact) ? plan?.PlanDigest : null, executionActions, publication, publication == "published" ? project.PublishedAtUtc : null));
    }
}
