using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Modules.Projects;
using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

// Development adapter. Approval requires explicit human findings and privacy confirmation;
// bytes alone never establish performance. Development-only registration.
public sealed class StoredReportDraftAdmission(IReportArtifactStore store) : IRecordedReportAdmission
{
    public bool Supports(string kind) => kind is ApprovedReportingBoundary.Submitted or ApprovedReportingBoundary.Rejected or ApprovedReportingBoundary.Approved;
    public bool SupportsApproval(int? stage) => stage is null or > 0;

    public async Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller, RecordReportCommand command,
        MoonDbContext db, CancellationToken ct)
    {
        var subject = caller.FindFirstValue("sub");
        if (!Supports(command.Kind) || db.Database.CurrentTransaction is null
            || caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject))
            return null;
        try
        {
            await store.ReadVerifiedAsync(new(command.Identity, command.ReportId,
                ReportArtifactKind.PrivateReport, command.ReportDigest), ct);
            if (command.Kind == ApprovedReportingBoundary.Approved)
                return command.Identity.StageSequence is null
                    ? await FinalReportReview.VerifyApprovalAsync(command, db, store, subject, ct)
                    : await VerifyStageApprovalAsync(command, db, subject, ct);
            if (command.Kind == ApprovedReportingBoundary.Submitted && command.Identity.StageSequence is null)
            {
                if (command.FinalReportEvidence is null) return null;
                var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                    v.ProjectId == command.Identity.ProjectId && v.Id == command.Identity.ApprovedVersionId, ct);
                if (version is null || !version.IsLocked || version.LockedAtUtc is null) return null;
                var plan = CompleteProjectPlan.BuildReview(version);
                if (!plan.StructurallyComplete || plan.PlanDigest != command.Identity.PlanDigest) return null;
                var manifest = await FinalReportEvidenceManifest.CreateAsync(command, version, db, store, subject, ct);
                if (manifest is null) return null;
                foreach (var digest in manifest.AttachmentDigests)
                    await store.ReadVerifiedAsync(new(command.Identity, command.ReportId, ReportArtifactKind.FinalReportEvidence, digest), ct);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                await store.PutAsync(new(command.Identity, command.ReportId, ReportArtifactKind.FinalReportEvidenceManifest, hash), bytes, ct);
                return new(subject, FinalReportEvidenceManifest.ReferencePrefix + hash, null, null, null);
            }
            if (command.FinalReportEvidence is not null) return null;
            if (command.Kind == ApprovedReportingBoundary.Submitted && command.Identity.StageSequence is int sequence)
            {
                var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                    v.ProjectId == command.Identity.ProjectId && v.Id == command.Identity.ApprovedVersionId, ct);
                if (version is null || !version.IsLocked || version.LockedAtUtc is null) return null;
                var plan = CompleteProjectPlan.BuildReview(version);
                if (!plan.StructurallyComplete || plan.PlanDigest != command.Identity.PlanDigest) return null;
                var stage = plan.Stages?.SingleOrDefault(x => x.Number == sequence);
                if (stage is null) return null;
                if (plan.StageEvidenceRequirementsComplete)
                {
                    var manifest = StageEvidenceManifest.Create(command, stage, subject);
                    if (manifest is null) return null;
                    foreach (var digest in manifest.AttachmentDigests)
                        await store.ReadVerifiedAsync(new(command.Identity, command.ReportId, ReportArtifactKind.StageEvidence, digest), ct);
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
                    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    await store.PutAsync(new(command.Identity, command.ReportId, ReportArtifactKind.StageEvidenceManifest, hash), bytes, ct);
                    return new(subject, StageEvidenceManifest.ReferencePrefix + hash, null, null, null);
                }
                if (command.StageEvidence is not null) return null;
            }
            return new(subject, "sha256:" + command.ReportDigest, null, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    // Called after the shared authority lock, project lock and exact revision check.
    private async Task<VerifiedReportProof?> VerifyStageApprovalAsync(RecordReportCommand command,
        MoonDbContext db, string subject, CancellationToken ct)
    {
        var selection = command.StageApproval;
        var id = command.Identity;
        if (id.StageSequence is not int sequence || selection is not { PrivacyReviewed:true, HumanApproval:true }
            || selection.FindingId == Guid.Empty || selection.PublicDraftCommandId == Guid.Empty
            || !ApprovedReportingBoundary.ValidDigest(selection.PublicDigest)) return null;
        var project = await db.Projects.AsNoTracking().SingleAsync(p=>p.Id==id.ProjectId,ct);
        var version = await db.ProjectVersions.AsNoTracking().SingleAsync(v=>v.Id==id.ApprovedVersionId && v.ProjectId==id.ProjectId,ct);
        var plan = CompleteProjectPlan.BuildReview(version);
        var terms = plan.Stages?.SingleOrDefault(s=>s.Number==sequence);
        if (!plan.StageEvidenceRequirementsComplete || plan.PlanDigest!=id.PlanDigest || terms is null) return null;
        var projectKey=id.ProjectId.ToString("D");
        var orgKey=project.OrganizationId.ToString("D");
        var scope=projectKey+":"+sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report" && a.SubjectId==scope
            && (a.Action=="execution.report.recorded" || a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction
                || a.Action=="execution.report.public_draft_prepared")).ToListAsync(ct);
        if(rows.Any(a=>a.ProjectId!=projectKey||a.OrganizationId!=orgKey))return null;
        var history=new List<ApprovedReportEvent>();
        foreach(var row in rows.Where(a=>a.Action=="execution.report.recorded"))
        {
            var e=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
            if(e is null||e.ActorSubject!=row.ActorSubject)return null;
            history.Add(e);
        }
        var state=ApprovedReportingBoundary.Replay(id,history.OrderBy(e=>e.Revision));
        if(state.State!=ApprovedReportingBoundary.Submitted||state.Revision!=command.ExpectedRevision
            ||state.ReportId!=command.ReportId||state.ReportDigest!=command.ReportDigest)return null;
        var submitted=history.Single(e=>e.EventId==state.LastEventId);
        if(!submitted.EvidenceRef.StartsWith(StageEvidenceManifest.ReferencePrefix,StringComparison.Ordinal))return null;
        var manifestDigest=submitted.EvidenceRef[StageEvidenceManifest.ReferencePrefix.Length..];
        if(!ApprovedReportingBoundary.ValidDigest(manifestDigest))return null;
        var manifestBytes=await store.ReadVerifiedAsync(new(id,command.ReportId,ReportArtifactKind.StageEvidenceManifest,manifestDigest),ct);
        var manifest=JsonSerializer.Deserialize<StageEvidenceManifest>(manifestBytes);
        if(manifest is null||manifest.SubmittedBy!=submitted.ActorSubject
            ||!manifest.Matches(id,command.ReportId,command.ReportDigest,command.ExpectedRevision,terms))return null;
        foreach(var digest in manifest.AttachmentDigests)
            await store.ReadVerifiedAsync(new(id,command.ReportId,ReportArtifactKind.StageEvidence,digest),ct);

        // A later finding invalidates an older choice. Equal latest timestamps are
        // ambiguous and fail closed; the reviewer can record a fresh finding.
        var findings=new List<(StageFindingsReceipt Finding,DateTimeOffset At)>();
        foreach(var row in rows.Where(a=>a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction))
        {
            var f=JsonSerializer.Deserialize<StageFindingsReceipt>(row.AfterJson??"null");
            if(f is null||f.Identity!=id||f.FindingId.ToString("D")!=row.CorrelationId||f.ReviewerSubject!=row.ActorSubject)return null;
            if(f.ReportId!=command.ReportId||f.Revision!=command.ExpectedRevision)continue;
            if(f.SubmissionEventId!=submitted.EventId||f.ManifestDigest!=manifestDigest||f.ReportDigest!=command.ReportDigest)return null;
            findings.Add((f,row.OccurredAtUtc));
        }
        var ordered=findings.OrderByDescending(x=>x.At).ToArray();
        if(ordered.Length==0||(ordered.Length>1&&ordered[0].At==ordered[1].At))return null;
        var selected=ordered[0].Finding;
        if(selected.FindingId!=selection.FindingId||selected.ReviewerSubject!=subject
            ||!selected.EvidenceComplete||!selected.ObligationsFulfilled||!selected.KpisAchieved
            ||string.IsNullOrWhiteSpace(selected.EvidenceFinding)||string.IsNullOrWhiteSpace(selected.ObligationFinding)
            ||string.IsNullOrWhiteSpace(selected.KpiFinding))return null;

        var drafts=rows.Where(a=>a.Action=="execution.report.public_draft_prepared"
            &&a.CorrelationId==selection.PublicDraftCommandId.ToString("D")).ToArray();
        if(drafts.Length!=1||drafts[0].ActorSubject!=subject)return null;
        var draft=JsonSerializer.Deserialize<PreparedReportPublicDraft>(drafts[0].AfterJson??"null");
        if(draft is null||draft.Identity!=id||draft.ReportId!=command.ReportId||draft.ReportDigest!=command.ReportDigest
            ||draft.Revision!=command.ExpectedRevision||draft.PublicDigest!=selection.PublicDigest)return null;
        var publicBytes=await store.ReadVerifiedAsync(new(id,command.ReportId,ReportArtifactKind.PublicRepresentation,draft.PublicDigest),ct);
        if(string.IsNullOrWhiteSpace(new System.Text.UTF8Encoding(false,true).GetString(publicBytes)))return null;
        // The approval event records the exact human-selected findings and reviewed public draft.
        return new(subject,$"stage-review:{selected.FindingId:D}:{selection.PublicDraftCommandId:D}",draft.PublicDigest,
            new StagePerformanceFacts(true,selected.EvidenceComplete,selected.ObligationsFulfilled,selected.KpisAchieved,
                selection.HumanApproval,false,true),null);
    }
}
