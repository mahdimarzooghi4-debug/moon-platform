using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record FinalReviewFinding(bool? Reviewed, string? Rationale)
{
    public bool Valid() => Reviewed.HasValue && !string.IsNullOrWhiteSpace(Rationale) && Rationale.Length <= 8000;
}
public sealed record FinalReviewFindings(FinalReviewFinding Outcomes, FinalReviewFinding Kpis,
    FinalReviewFinding SocialEffects, FinalReviewFinding PlanComparison, FinalReviewFinding OperationalSummary,
    FinalReviewFinding FinancialSummary, FinalReviewFinding Evidence)
{
    private FinalReviewFinding[] All() => [Outcomes,Kpis,SocialEffects,PlanComparison,OperationalSummary,FinancialSummary,Evidence];
    public bool Valid() => All().All(f=>f?.Valid()==true);
    public bool AllReviewed() => Valid() && All().All(f=>f.Reviewed==true);
}
public sealed record RecordFinalFindings(Guid VersionId, string PlanDigest, string ReportDigest, int ExpectedRevision,
    string ManifestDigest, Guid CommandId, FinalReviewFindings Findings);
public sealed record FinalFindingsReceipt(ReportIdentity Identity, Guid ReportId, string ReportDigest,
    int Revision, Guid SubmissionEventId, string ManifestDigest, Guid FindingId, string ReviewerSubject, FinalReviewFindings Findings);
internal sealed record VerifiedFinalSubmission(string OrganizationKey, ApprovedReportEvent Submission,
    string ManifestDigest, FinalReportEvidenceManifest Manifest);

internal static class FinalReportReview
{
    public const string FindingsAction = "execution.report.final_findings_recorded";

    // Caller holds shared authority and project locks. Do not infer any human finding.
    internal static async Task<VerifiedFinalSubmission?> VerifySubmissionAsync(ReportIdentity id, Guid reportId,
        string reportDigest, int revision, MoonDbContext db, IReportArtifactStore store, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null || id.StageSequence is not null || !ApprovedReportingBoundary.ValidIdentity(id)
            || reportId==Guid.Empty || !ApprovedReportingBoundary.ValidDigest(reportDigest) || revision<1) return null;
        var project=await db.Projects.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==id.ProjectId,ct);
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==id.ApprovedVersionId&&v.ProjectId==id.ProjectId,ct);
        if(project is null||version is null||!version.IsLocked||version.LockedAtUtc is null)return null;
        var key=id.ProjectId.ToString("D");
        var org=project.OrganizationId.ToString("D");
        var scope=key+":final";
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report"&&a.SubjectId==scope
            &&a.Action=="execution.report.recorded").ToListAsync(ct);
        var events=new List<ApprovedReportEvent>();
        foreach(var row in rows)
        {
            var e=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
            if(e is null||e.Identity!=id||e.ActorSubject!=row.ActorSubject||row.ProjectId!=key||row.OrganizationId!=org)return null;
            events.Add(e);
        }
        var state=ApprovedReportingBoundary.Replay(id,events.OrderBy(e=>e.Revision));
        if(state.State!=ApprovedReportingBoundary.Submitted||state.Revision!=revision||state.ReportId!=reportId||state.ReportDigest!=reportDigest)return null;
        var submitted=events.Single(e=>e.EventId==state.LastEventId);
        if(!submitted.EvidenceRef.StartsWith(FinalReportEvidenceManifest.ReferencePrefix,StringComparison.Ordinal))return null;
        var manifestDigest=submitted.EvidenceRef[FinalReportEvidenceManifest.ReferencePrefix.Length..];
        if(!ApprovedReportingBoundary.ValidDigest(manifestDigest))return null;
        var stages=await FinalReportEvidenceManifest.GetApprovedStagesAsync(id,version,db,store,ct);
        if(stages is null)return null;
        await store.ReadVerifiedAsync(new(id,reportId,ReportArtifactKind.PrivateReport,reportDigest),ct);
        var bytes=await store.ReadVerifiedAsync(new(id,reportId,ReportArtifactKind.FinalReportEvidenceManifest,manifestDigest),ct);
        var manifest=JsonSerializer.Deserialize<FinalReportEvidenceManifest>(bytes);
        if(manifest is null||manifest.SubmittedBy!=submitted.ActorSubject||!manifest.Matches(id,reportId,reportDigest,revision,stages))return null;
        foreach(var digest in manifest.AttachmentDigests)
            await store.ReadVerifiedAsync(new(id,reportId,ReportArtifactKind.FinalReportEvidence,digest),ct);
        return new(org,submitted,manifestDigest,manifest);
    }

    internal static async Task<VerifiedReportProof?> VerifyApprovalAsync(RecordReportCommand command,
        MoonDbContext db, IReportArtifactStore store, string subject, CancellationToken ct)
    {
        var selection=command.FinalApproval;
        var id=command.Identity;
        if(selection is not {PrivacyReviewed:true,HumanApproval:true}||selection.FindingId==Guid.Empty
            ||selection.PublicDraftCommandId==Guid.Empty||!ApprovedReportingBoundary.ValidDigest(selection.PublicDigest))return null;
        var verified=await VerifySubmissionAsync(id,command.ReportId,command.ReportDigest,command.ExpectedRevision,db,store,ct);
        if(verified is null)return null;
        var key=id.ProjectId.ToString("D");
        var scope=key+":final";
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report"&&a.SubjectId==scope
            &&(a.Action==FindingsAction||a.Action=="execution.report.public_draft_prepared")).ToListAsync(ct);
        if(rows.Any(a=>a.ProjectId!=key||a.OrganizationId!=verified.OrganizationKey))return null;
        var findings=new List<(FinalFindingsReceipt Finding,DateTimeOffset At)>();
        foreach(var row in rows.Where(a=>a.Action==FindingsAction))
        {
            var f=JsonSerializer.Deserialize<FinalFindingsReceipt>(row.AfterJson??"null");
            if(f is null||f.Identity!=id||f.FindingId.ToString("D")!=row.CorrelationId||f.ReviewerSubject!=row.ActorSubject||f.Findings?.Valid()!=true)return null;
            if(f.ReportId!=command.ReportId||f.Revision!=command.ExpectedRevision)continue;
            if(f.SubmissionEventId!=verified.Submission.EventId||f.ManifestDigest!=verified.ManifestDigest||f.ReportDigest!=command.ReportDigest)return null;
            findings.Add((f,row.OccurredAtUtc));
        }
        var ordered=findings.OrderByDescending(x=>x.At).ToArray();
        if(ordered.Length==0||(ordered.Length>1&&ordered[0].At==ordered[1].At))return null;
        var selected=ordered[0].Finding;
        if(selected.FindingId!=selection.FindingId||selected.ReviewerSubject!=subject||!selected.Findings.AllReviewed())return null;
        var drafts=rows.Where(a=>a.Action=="execution.report.public_draft_prepared"
            &&a.CorrelationId==selection.PublicDraftCommandId.ToString("D")).ToArray();
        if(drafts.Length!=1||drafts[0].ActorSubject!=subject)return null;
        var draft=JsonSerializer.Deserialize<PreparedReportPublicDraft>(drafts[0].AfterJson??"null");
        if(draft is null||draft.Identity!=id||draft.ReportId!=command.ReportId||draft.ReportDigest!=command.ReportDigest
            ||draft.Revision!=command.ExpectedRevision||draft.PublicDigest!=selection.PublicDigest)return null;
        var bytes=await store.ReadVerifiedAsync(new(id,command.ReportId,ReportArtifactKind.PublicRepresentation,draft.PublicDigest),ct);
        if(string.IsNullOrWhiteSpace(new System.Text.UTF8Encoding(false,true).GetString(bytes)))return null;
        var sequences=verified.Manifest.ApprovedStages.Select(s=>s.StageSequence).ToArray();
        var fnd=selected.Findings;
        return new(subject,$"final-review:{selected.FindingId:D}:{selection.PublicDraftCommandId:D}",draft.PublicDigest,null,
            new FinalReportFacts(sequences,sequences,true,true,fnd.Outcomes.Reviewed==true,fnd.Kpis.Reviewed==true,
                fnd.SocialEffects.Reviewed==true,fnd.PlanComparison.Reviewed==true,fnd.OperationalSummary.Reviewed==true,
                fnd.FinancialSummary.Reviewed==true,fnd.Evidence.Reviewed==true,selection.HumanApproval,false));
    }
}
