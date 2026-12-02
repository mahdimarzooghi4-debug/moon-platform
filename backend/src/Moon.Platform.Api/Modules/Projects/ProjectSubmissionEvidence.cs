using System.Text.Json;
using Moon.Platform.Api.Common.Auditing;

namespace Moon.Platform.Api.Modules.Projects;

// Read-only consistency check, not a signature, authorization or historical financial evidence.
public static class ProjectSubmissionEvidence
{
    public static string? Blocker(IReadOnlyList<AuditEvent> submissions, Guid projectId,
        Guid startupOrganizationId, SubmittedPlanReview plan)
    {
        if (submissions.Count == 0) return "submission_audit_missing";
        if (submissions.Count != 1) return "submission_audit_ambiguous";
        var audit = submissions[0];
        if (audit.Action != "project.submitted" || audit.SubjectType != "project"
            || audit.SubjectId != projectId.ToString() || audit.ProjectId != projectId.ToString()
            || audit.OrganizationId != startupOrganizationId.ToString()
            || string.IsNullOrWhiteSpace(audit.ActorSubject) || string.IsNullOrWhiteSpace(audit.CorrelationId))
            return "submission_audit_mismatch";
        if (string.IsNullOrWhiteSpace(audit.AfterJson)) return "submission_audit_missing";
        try
        {
            using var json = JsonDocument.Parse(audit.AfterJson);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.EnumerateObject().GroupBy(x => x.Name, StringComparer.Ordinal).Any(x => x.Count() != 1))
                return "submission_audit_mismatch";
            if (!root.TryGetProperty("PlanDigest", out var digest) || digest.ValueKind == JsonValueKind.Null)
                return "submission_audit_missing";
            if (digest.ValueKind != JsonValueKind.String || plan.PlanDigest is null
                || !string.Equals(digest.GetString(), plan.PlanDigest, StringComparison.Ordinal)
                || !root.TryGetProperty("VersionId", out var id) || id.ValueKind != JsonValueKind.String
                || !id.TryGetGuid(out var versionId) || versionId != plan.VersionId
                || !root.TryGetProperty("CurrentVersionNumber", out var number) || number.ValueKind != JsonValueKind.Number
                || !number.TryGetInt32(out var versionNumber) || versionNumber != plan.VersionNumber
                || !root.TryGetProperty("IsLocked", out var locked) || locked.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("Status", out var status) || status.ValueKind != JsonValueKind.String
                || status.GetString() != ProjectStatuses.Submitted)
                return "submission_audit_mismatch";
            return null;
        }
        catch (JsonException)
        {
            return "submission_audit_mismatch";
        }
    }
}
