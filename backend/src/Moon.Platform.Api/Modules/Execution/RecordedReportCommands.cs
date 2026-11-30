using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record RecordReportCommand(ReportIdentity Identity, string Kind, Guid ReportId,
    string ReportDigest, int ExpectedRevision, Guid CommandId, string? RejectionReason = null, StageEvidenceSubmission? StageEvidence = null, StageApprovalSelection? StageApproval = null, FinalReportEvidenceSubmission? FinalReportEvidence = null, FinalApprovalSelection? FinalApproval = null);
public sealed record StageApprovalSelection(Guid FindingId, Guid PublicDraftCommandId, string PublicDigest,
    bool PrivacyReviewed, bool HumanApproval);
public sealed record FinalApprovalSelection(Guid FindingId, Guid PublicDraftCommandId, string PublicDigest,
    bool PrivacyReviewed, bool HumanApproval);
public sealed record VerifiedReportProof(string ActorSubject, string EvidenceRef,
    string? ApprovedPublicDigest, StagePerformanceFacts? StagePerformance, FinalReportFacts? FinalReport);
public sealed record RecordedReportResult(string Code, RecordedReportState? State = null);

// Server adapter must authorize the exact command, hold shared authority and
// execution locks, verify the immutable report/evidence artifact and bind it to
// the approved start baseline. For approval, it must validate the exact public
// representation for privacy and supply its digest. No runtime adapter is registered.
// Publication is deliberately excluded from this user command.
public interface IRecordedReportAdmission
{
    bool Supports(string kind) => true;
    bool SupportsApproval(int? stage) => Supports(ApprovedReportingBoundary.Approved);
    Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller, RecordReportCommand command,
        MoonDbContext db, CancellationToken ct);
}

public sealed class RecordedReportCommands(MoonDbContext db, IRecordedReportAdmission admission)
{
    public async Task<RecordedReportResult> ExecuteAsync(ClaimsPrincipal caller, RecordReportCommand command,
        CancellationToken ct = default)
    {
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject) || subject.Length > 200)
            return new("report_authority_required");
        var identity = command.Identity;
        if (!ApprovedReportingBoundary.ValidIdentity(identity) || command.ReportId == Guid.Empty
            || command.CommandId == Guid.Empty || command.ExpectedRevision < 0
            || !ApprovedReportingBoundary.ValidDigest(command.ReportDigest)
            || command.Kind is not (ApprovedReportingBoundary.Submitted or ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Rejected))
            return new("invalid_report_command");
        if (command.FinalApproval is not null && (command.Kind != ApprovedReportingBoundary.Approved || identity.StageSequence is not null))
            return new("invalid_report_command");
        if (command.StageApproval is not null && (command.Kind != ApprovedReportingBoundary.Approved || identity.StageSequence is null))
            return new("invalid_report_command");
        if (command.FinalReportEvidence is not null && (command.Kind != ApprovedReportingBoundary.Submitted || identity.StageSequence is not null || command.StageEvidence is not null))
            return new("invalid_report_command");
        if (command.StageEvidence is not null && (command.Kind != ApprovedReportingBoundary.Submitted || identity.StageSequence is null))
            return new("invalid_report_command");
        if (command.Kind == ApprovedReportingBoundary.Rejected
            ? string.IsNullOrWhiteSpace(command.RejectionReason) || command.RejectionReason.Length > 4000
            : command.RejectionReason is not null)
            return new("invalid_rejection_reason");
        if (command.Kind != ApprovedReportingBoundary.Submitted && !caller.HasClaim("roles",SystemRoles.ProductOwner))
            return new("report_authority_required");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var authority=new ScopedCapabilityService(db);
        var authorized=command.Kind==ApprovedReportingBoundary.Submitted
            ? await authority.AuthorizeStartupReportAsync(caller,identity.ProjectId,ct)
            : await authority.AuthorizeAinehAsync(caller,identity.StageSequence is null
                ? "project.final_report.approve"
                : command.Kind==ApprovedReportingBoundary.Approved ? "stage.performance.approve" : "stage.report.review",ct);
        if(!authorized) return new("report_authority_required");
        if (!admission.Supports(command.Kind) || (command.Kind == ApprovedReportingBoundary.Approved
            && !admission.SupportsApproval(identity.StageSequence))) return new("report_evidence_not_verified");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\" = {identity.ProjectId} FOR UPDATE",ct);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==identity.ProjectId,ct);
        if (project is null) return new("project_not_found");
        if (project.Status != ProjectStatuses.Published || project.PublishedAtUtc is null)
            return new("project_not_published");
        if (command.Kind != ApprovedReportingBoundary.Submitted
            && (!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db,subject,ct)
                || await db.Organizations.AsNoTracking().CountAsync(o=>o.Type=="creative_house",ct)!=1))
            return new("report_authority_required");
        if (!await db.Users.AsNoTracking().AnyAsync(u=>u.ExternalSubject==subject && u.IsActive,ct))
            return new("report_authority_required");

        var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==project.Id
            && v.VersionNumber==project.CurrentVersionNumber,ct);
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,project.Id,ct);
        if(redesign.Code!="ok")return new(redesign.Code);
        if(redesign.Last?.Kind==ShortfallRedesignCommands.Approved)
            version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==project.Id
                &&v.Id==redesign.Last.VersionId,ct);
        if (version is null || version.Id!=identity.ApprovedVersionId || !version.IsLocked || version.LockedAtUtc is null)
            return new("approved_plan_changed");
        var plan = CompleteProjectPlan.BuildReview(version);
        if (!plan.StructurallyComplete || plan.PlanDigest!=identity.PlanDigest
            || (identity.StageSequence is int stage && (plan.Stages is null || !plan.Stages.Any(s=>s.Number==stage))))
            return new("approved_plan_changed");
        var projectKey = project.Id.ToString();
        if (await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.SubjectType=="project" && a.SubjectId==projectKey
            && (a.Action=="execution.project.stopped" || a.Action=="execution.operational_closed"),ct))
            return new("report_lifecycle_closed");
        var starts = await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="project" && a.SubjectId==projectKey
            && a.Action=="execution.start.authorized").Take(2).ToListAsync(ct);
        if (starts.Count != 1 || starts[0].ProjectId != projectKey || starts[0].OrganizationId != project.OrganizationId.ToString()
            || !MatchesStart(starts[0],identity))
            return new("start_authorization_not_verified");

        var scope = projectKey + ":" + (identity.StageSequence?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
        var records = await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report" && a.SubjectId==scope
            && a.Action=="execution.report.recorded").ToListAsync(ct);
        List<ApprovedReportEvent> history = [];
        RecordedReportState state;
        try
        {
            foreach (var record in records)
            {
                var e = JsonSerializer.Deserialize<ApprovedReportEvent>(record.AfterJson ?? "");
                if (e is null || e.ActorSubject!=record.ActorSubject || e.Identity.ProjectId.ToString()!=record.ProjectId
                    || record.OrganizationId!=project.OrganizationId.ToString())
                    return new("report_history_invalid");
                history.Add(e);
            }
            history = history.OrderBy(e=>e.Revision).ToList();
            state = ApprovedReportingBoundary.Replay(identity,history);
        }
        catch (Exception e) when(e is JsonException or InvalidOperationException or OverflowException)
        { return new("report_history_invalid"); }
        var correlation = command.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.report-command:" + correlation}, 0))",ct);
        if (await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.CorrelationId==correlation,ct))
            return new("command_already_recorded");
        if (state.Revision!=command.ExpectedRevision)
            return new("report_revision_changed");

        var proof = await admission.VerifyAsync(caller,command,db,ct);
        if (proof is null || proof.ActorSubject != subject || string.IsNullOrWhiteSpace(proof.EvidenceRef)
            || proof.EvidenceRef.Length > 200)
            return new("report_evidence_not_verified");

        if (command.Kind == ApprovedReportingBoundary.Approved)
        {
            string? blocker;
            if (identity.StageSequence is not null)
                blocker = proof.StagePerformance is null ? "performance_evidence_required" : StagePerformanceBoundary.Blocker(proof.StagePerformance);
            else
            {
                // Final evidence must cover exactly the stage IDs in the actual plan.
                var sequences = plan.Stages?.Select(s=>s.Number).ToArray() ?? [];
                blocker = proof.FinalReport is null
                    || !sequences.ToHashSet().SetEquals(proof.FinalReport.ApprovedStageSequences)
                    ? "final_evidence_required" : OperationalCloseoutBoundary.Blocker(proof.FinalReport);
                if (blocker is null)
                    blocker = await RecordedStageCompletionBlockerAsync(db, identity, project.OrganizationId, sequences, ct);
            }
            if (blocker is not null) return new(blocker);
        }

        var next = new ApprovedReportEvent(Guid.NewGuid(),identity,checked(state.Revision+1),state.LastEventId,
            command.Kind,command.ReportId,command.ReportDigest,subject,proof.EvidenceRef,command.RejectionReason,
            command.Kind==ApprovedReportingBoundary.Approved ? proof.ApprovedPublicDigest : null);
        history.Add(next);
        try { state=ApprovedReportingBoundary.Replay(identity,history); }
        catch(InvalidOperationException) { return new("report_transition_invalid"); }
        var audit = new AuditWriter(db);
        await audit.AppendAsync(new AuditWriteRequest(subject,"execution.report.recorded","approved_report",scope,correlation,
            OrganizationId:project.OrganizationId.ToString(),ProjectId:projectKey,AfterJson:JsonSerializer.Serialize(next)),ct);
        if (command.Kind==ApprovedReportingBoundary.Approved)
        {
            // Durable intent, not actual publication, SMS or disbursement.
            await audit.AppendAsync(new AuditWriteRequest(subject,"execution.report.publication_requested","approved_report",scope,correlation,
                OrganizationId:project.OrganizationId.ToString(),ProjectId:projectKey,
                AfterJson:JsonSerializer.Serialize(new {ApprovalEventId=next.EventId,identity,next.ReportId,next.PublicDigest})),ct);
            if (identity.StageSequence is null)
                await audit.AppendAsync(new AuditWriteRequest(subject,"execution.operational_closed","project",projectKey,correlation,
                    OrganizationId:project.OrganizationId.ToString(),ProjectId:projectKey,
                    AfterJson:JsonSerializer.Serialize(new {ApprovalEventId=next.EventId,identity,next.ReportId})),ct);
        }
        await tx.CommitAsync(ct);
        return new("applied",state);
    }

    // Independent database check: external evidence cannot substitute for
    // an actual recorded Aineh performance approval on each exact stage.
    // Called under the authority and project locks held by ExecuteAsync.
    private static async Task<string?> RecordedStageCompletionBlockerAsync(MoonDbContext db,
        ReportIdentity identity, Guid startupOrganizationId, IReadOnlyList<int> sequences, CancellationToken ct)
    {
        var key = identity.ProjectId.ToString();
        var prefix = key + ":";
        var rows = await db.AuditEvents.AsNoTracking().Where(a => a.SubjectType == "approved_report"
            && a.Action == "execution.report.recorded" && (a.ProjectId == key || a.SubjectId.StartsWith(prefix)))
            .ToListAsync(ct);
        var histories = sequences.ToDictionary(n => n, _ => new List<ApprovedReportEvent>());
        try
        {
            foreach (var row in rows)
            {
                var e = JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson ?? "");
                if (e is null || e.Identity.ProjectId != identity.ProjectId
                    || e.Identity.ApprovedVersionId != identity.ApprovedVersionId || e.Identity.PlanDigest != identity.PlanDigest
                    || row.ActorSubject != e.ActorSubject || row.ProjectId != key
                    || row.OrganizationId != startupOrganizationId.ToString())
                    return "stage_completion_history_invalid";
                var expectedScope = prefix + (e.Identity.StageSequence?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final");
                if (row.SubjectId != expectedScope) return "stage_completion_history_invalid";
                if (e.Identity.StageSequence is null) continue;
                if (!histories.TryGetValue(e.Identity.StageSequence.Value, out var history))
                    return "stage_completion_history_invalid";
                history.Add(e);
            }
            foreach (var (sequence, history) in histories)
            {
                var state = ApprovedReportingBoundary.Replay(identity with { StageSequence = sequence },
                    history.OrderBy(e => e.Revision));
                if (state.State is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published))
                    return "all_approved_stages_must_be_complete";
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or OverflowException)
        { return "stage_completion_history_invalid"; }
    }

    internal static bool MatchesStart(AuditEvent record,ReportIdentity identity)
    {
        try
        {
            using var d=JsonDocument.Parse(record.AfterJson ?? "");
            var r=d.RootElement;
            return r.ValueKind==JsonValueKind.Object && r.TryGetProperty("VersionId",out var v)
                && v.ValueKind==JsonValueKind.String && v.TryGetGuid(out var version) && version==identity.ApprovedVersionId
                && r.TryGetProperty("PlanDigest",out var digest) && digest.ValueKind==JsonValueKind.String
                && digest.GetString()==identity.PlanDigest;
        }
        catch(JsonException) { return false; }
    }
}
