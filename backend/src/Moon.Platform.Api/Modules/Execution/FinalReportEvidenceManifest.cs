using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record FinalReportEvidenceSubmission(
    string OutcomesSummary, string KpiSummary, string SocialEffectsSummary, string PlanComparisonSummary,
    string OperationalSummary, string FinancialSummary, string EvidenceSummary, bool ReportContainsEvidence,
    string[] AttachmentDigests);

public sealed record FinalReportApprovedStageReference(int StageSequence, Guid ReportId, string ReportDigest,
    Guid ApprovalEventId, string PublicDigest);

public sealed record FinalReportEvidenceManifest(ReportIdentity Identity, Guid ReportId, string ReportDigest,
    int Revision, string SubmittedBy, FinalReportApprovedStageReference[] ApprovedStages,
    string OutcomesSummary, string KpiSummary, string SocialEffectsSummary, string PlanComparisonSummary,
    string OperationalSummary, string FinancialSummary, string EvidenceSummary, bool ReportContainsEvidence,
    string[] AttachmentDigests)
{
    public const string ReferencePrefix = "final-evidence-sha256:";

    public static async Task<FinalReportEvidenceManifest?> CreateAsync(RecordReportCommand command,
        ProjectVersion version, MoonDbContext db, IReportArtifactStore store, string subject, CancellationToken ct)
    {
        var plan = CompleteProjectPlan.BuildReview(version);
        var input = command.FinalReportEvidence;
        if (command.Kind != ApprovedReportingBoundary.Submitted || command.Identity.StageSequence is not null
            || command.ReportId == Guid.Empty || !ApprovedReportingBoundary.ValidDigest(command.ReportDigest)
            || command.ExpectedRevision < 0 || command.ExpectedRevision == int.MaxValue || input is null
            || !ValidInput(input) || string.IsNullOrWhiteSpace(subject)) return null;
        var approved = await GetApprovedStagesAsync(command.Identity, version, db, store, ct);
        if (approved is null) return null;
        return new(command.Identity, command.ReportId, command.ReportDigest, command.ExpectedRevision + 1, subject,
            approved, input.OutcomesSummary.Trim(), input.KpiSummary.Trim(), input.SocialEffectsSummary.Trim(),
            input.PlanComparisonSummary.Trim(), input.OperationalSummary.Trim(), input.FinancialSummary.Trim(),
            input.EvidenceSummary.Trim(), input.ReportContainsEvidence,
            input.AttachmentDigests.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }

    public bool Matches(ReportIdentity identity, Guid reportId, string reportDigest, int revision,
        IReadOnlyList<FinalReportApprovedStageReference> approvedStages) =>
        Identity == identity && identity.StageSequence is null && ReportId == reportId && ReportDigest == reportDigest
        && Revision == revision && !string.IsNullOrWhiteSpace(SubmittedBy)
        && ApprovedStages.SequenceEqual(approvedStages)
        && ValidInput(new(OutcomesSummary,KpiSummary,SocialEffectsSummary,PlanComparisonSummary,
            OperationalSummary,FinancialSummary,EvidenceSummary,ReportContainsEvidence,AttachmentDigests));

    public static async Task<FinalReportApprovedStageReference[]?> GetApprovedStagesAsync(ReportIdentity finalIdentity,
        ProjectVersion version, MoonDbContext db, IReportArtifactStore store, CancellationToken ct)
    {
        try
        {
            var plan = CompleteProjectPlan.BuildReview(version);
            if (!ApprovedReportingBoundary.ValidIdentity(finalIdentity) || finalIdentity.StageSequence is not null
                || !plan.StructurallyComplete || plan.PlanDigest != finalIdentity.PlanDigest || plan.Stages is null
                || plan.Stages.Count == 0 || plan.Stages.Select(s=>s.Number).Distinct().Count()!=plan.Stages.Count)
                return null;
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==finalIdentity.ProjectId,ct);
            if (project is null) return null;
            var projectKey=project.Id.ToString("D");
            var orgKey=project.OrganizationId.ToString("D");
            var result=new List<FinalReportApprovedStageReference>();
            foreach(var terms in plan.Stages.OrderBy(s=>s.Number))
            {
                var identity=finalIdentity with {StageSequence=terms.Number};
                var scope=projectKey+":"+terms.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report" && a.SubjectId==scope
                    && a.Action=="execution.report.recorded").ToListAsync(ct);
                if(rows.Count==0||rows.Any(a=>a.ProjectId!=projectKey||a.OrganizationId!=orgKey))return null;
                var events=new List<ApprovedReportEvent>();
                foreach(var row in rows)
                {
                    var e=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
                    if(e is null||e.Identity!=identity||e.ActorSubject!=row.ActorSubject)return null;
                    events.Add(e);
                }
                var state=ApprovedReportingBoundary.Replay(identity,events.OrderBy(e=>e.Revision));
                if(state.State is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published)
                    ||state.ReportId is not Guid reportId||state.ReportDigest is not string reportDigest)return null;
                var approved=events.LastOrDefault(e=>e.Kind==ApprovedReportingBoundary.Approved);
                if(approved is null||approved.ReportId!=reportId||approved.ReportDigest!=reportDigest
                    ||!ApprovedReportingBoundary.ValidDigest(approved.PublicDigest)
                    ||approved.PreviousEventId is not Guid submittedId)return null;
                var submitted=events.SingleOrDefault(e=>e.EventId==submittedId);
                if(submitted is null||submitted.Kind!=ApprovedReportingBoundary.Submitted
                    ||submitted.ReportId!=reportId||submitted.ReportDigest!=reportDigest
                    ||!submitted.EvidenceRef.StartsWith(StageEvidenceManifest.ReferencePrefix,StringComparison.Ordinal))return null;
                var stageManifestDigest=submitted.EvidenceRef[StageEvidenceManifest.ReferencePrefix.Length..];
                if(!ApprovedReportingBoundary.ValidDigest(stageManifestDigest))return null;
                var stageManifestBytes=await store.ReadVerifiedAsync(new(identity,reportId,ReportArtifactKind.StageEvidenceManifest,stageManifestDigest),ct);
                var stageManifest=JsonSerializer.Deserialize<StageEvidenceManifest>(stageManifestBytes);
                if(stageManifest is null||stageManifest.SubmittedBy!=submitted.ActorSubject
                    ||!stageManifest.Matches(identity,reportId,reportDigest,submitted.Revision,terms))return null;
                await store.ReadVerifiedAsync(new(identity,reportId,ReportArtifactKind.PrivateReport,reportDigest),ct);
                foreach(var digest in stageManifest.AttachmentDigests)
                    await store.ReadVerifiedAsync(new(identity,reportId,ReportArtifactKind.StageEvidence,digest),ct);

                var parts=approved.EvidenceRef.Split(':');
                if(parts.Length!=3||parts[0]!="stage-review"||!Guid.TryParseExact(parts[1],"D",out var findingId)
                    ||!Guid.TryParseExact(parts[2],"D",out var draftCommandId))return null;
                var reviewRows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report"&&a.SubjectId==scope
                    &&(a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction||a.Action=="execution.report.public_draft_prepared")).ToListAsync(ct);
                if(reviewRows.Any(a=>a.ProjectId!=projectKey||a.OrganizationId!=orgKey))return null;
                var findingRows=reviewRows.Where(a=>a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction
                    &&a.CorrelationId==findingId.ToString("D")).Take(2).ToArray();
                var draftRows=reviewRows.Where(a=>a.Action=="execution.report.public_draft_prepared"
                    &&a.CorrelationId==draftCommandId.ToString("D")).Take(2).ToArray();
                if(findingRows.Length!=1||draftRows.Length!=1||findingRows[0].ActorSubject!=approved.ActorSubject
                    ||draftRows[0].ActorSubject!=approved.ActorSubject)return null;
                var finding=JsonSerializer.Deserialize<StageFindingsReceipt>(findingRows[0].AfterJson??"null");
                var draft=JsonSerializer.Deserialize<PreparedReportPublicDraft>(draftRows[0].AfterJson??"null");
                if(finding is null||finding.FindingId!=findingId||finding.Identity!=identity||finding.ReportId!=reportId
                    ||finding.ReportDigest!=reportDigest||finding.Revision!=submitted.Revision||finding.SubmissionEventId!=submitted.EventId
                    ||finding.ManifestDigest!=stageManifestDigest||finding.ReviewerSubject!=approved.ActorSubject
                    ||!finding.EvidenceComplete||!finding.ObligationsFulfilled||!finding.KpisAchieved
                    ||string.IsNullOrWhiteSpace(finding.EvidenceFinding)||string.IsNullOrWhiteSpace(finding.ObligationFinding)
                    ||string.IsNullOrWhiteSpace(finding.KpiFinding))return null;
                if(draft is null||draft.Identity!=identity||draft.ReportId!=reportId||draft.ReportDigest!=reportDigest
                    ||draft.Revision!=submitted.Revision||draft.PublicDigest!=approved.PublicDigest)return null;
                await store.ReadVerifiedAsync(new(identity,reportId,ReportArtifactKind.PublicRepresentation,draft.PublicDigest),ct);
                result.Add(new(terms.Number,reportId,reportDigest,approved.EventId,approved.PublicDigest!));
            }
            return result.ToArray();
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or OverflowException
            or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static bool ValidInput(FinalReportEvidenceSubmission input) =>
        ValidText(input.OutcomesSummary)&&ValidText(input.KpiSummary)&&ValidText(input.SocialEffectsSummary)
        &&ValidText(input.PlanComparisonSummary)&&ValidText(input.OperationalSummary)
        &&ValidText(input.FinancialSummary)&&ValidText(input.EvidenceSummary)
        &&input.AttachmentDigests is {Length:<=32}
        &&input.AttachmentDigests.All(ApprovedReportingBoundary.ValidDigest)
        &&input.AttachmentDigests.Distinct(StringComparer.Ordinal).Count()==input.AttachmentDigests.Length
        &&(input.ReportContainsEvidence||input.AttachmentDigests.Length>0);

    private static bool ValidText(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=8000;
}
