using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record StageEvidenceSubmission(string ObservedResult, bool ReportContainsEvidence, string[] AttachmentDigests);

// A declaration of submitted results, not a reviewer finding or achieved outcome.
public sealed record StageEvidenceManifest(ReportIdentity Identity, Guid ReportId, string ReportDigest,
    int Revision, string SubmittedBy, string RequiredEvidence, string Deliverable, string Indicator,
    string TargetAndUnit, string MeasurementMethod, string ObservedResult, bool ReportContainsEvidence,
    string[] AttachmentDigests)
{
    public const string ReferencePrefix = "stage-evidence-sha256:";

    public static StageEvidenceManifest? Create(RecordReportCommand command, ProposedStageTerms stage, string actor)
    {
        var input = command.StageEvidence;
        if (command.Identity.StageSequence != stage.Number || string.IsNullOrWhiteSpace(stage.RequiredEvidence)
            || input is null || !ValidInput(input) || command.ExpectedRevision == int.MaxValue)
            return null;
        return new(command.Identity, command.ReportId, command.ReportDigest, command.ExpectedRevision + 1, actor,
            stage.RequiredEvidence, stage.Deliverable, stage.Indicator, stage.TargetAndUnit, stage.MeasurementMethod,
            input.ObservedResult.Trim(), input.ReportContainsEvidence, input.AttachmentDigests.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }

    public bool Matches(ReportIdentity identity, Guid reportId, string reportDigest, int revision, ProposedStageTerms stage) =>
        Identity == identity && identity.StageSequence == stage.Number && ReportId == reportId
        && ReportDigest == reportDigest && Revision == revision && !string.IsNullOrWhiteSpace(SubmittedBy)
        && !string.IsNullOrWhiteSpace(stage.RequiredEvidence) && RequiredEvidence == stage.RequiredEvidence
        && Deliverable == stage.Deliverable && Indicator == stage.Indicator && TargetAndUnit == stage.TargetAndUnit
        && MeasurementMethod == stage.MeasurementMethod
        && ValidInput(new(ObservedResult, ReportContainsEvidence, AttachmentDigests));

    private static bool ValidInput(StageEvidenceSubmission input) =>
        !string.IsNullOrWhiteSpace(input.ObservedResult) && input.ObservedResult.Length <= 8000
        && input.AttachmentDigests is { Length: <= 32 }
        && input.AttachmentDigests.All(ApprovedReportingBoundary.ValidDigest)
        && input.AttachmentDigests.Distinct(StringComparer.Ordinal).Count() == input.AttachmentDigests.Length
        && (input.ReportContainsEvidence || input.AttachmentDigests.Length > 0);
}
