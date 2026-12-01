namespace Moon.Platform.Api.Modules.Execution;

public sealed record ReportIdentity(Guid ProjectId, Guid ApprovedVersionId, string PlanDigest, int? StageSequence);
// Null StageSequence denotes the final comprehensive report; not an unbound stage.
public sealed record ApprovedReportEvent(Guid EventId, ReportIdentity Identity, int Revision,
    Guid? PreviousEventId, string Kind, Guid ReportId, string ReportDigest, string ActorSubject,
    string EvidenceRef, string? RejectionReason = null, string? PublicDigest = null);
public sealed record RecordedReportState(ReportIdentity Identity, int Revision, Guid? LastEventId,
    Guid? ReportId, string? ReportDigest, string State, string? PublicDigest);

public static class ApprovedReportingBoundary
{
    public const string Submitted = "SUBMITTED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Published = "PUBLISHED";
    public const string Empty = "EMPTY";

    public static bool ValidDigest(string? digest) => digest is {Length:64}
        && digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static bool ValidIdentity(ReportIdentity id) => id.ProjectId != Guid.Empty
        && id.ApprovedVersionId != Guid.Empty && ValidDigest(id.PlanDigest)
        && (id.StageSequence is null || id.StageSequence > 0);

    // Rebuild a recorded state, never infer satisfactory performance from submission.
    public static RecordedReportState Replay(ReportIdentity identity, IEnumerable<ApprovedReportEvent> history)
    {
        if (!ValidIdentity(identity)) throw new InvalidOperationException("Invalid report identity.");
        var state = new RecordedReportState(identity,0,null,null,null,Empty,null);
        var reportIds = new HashSet<Guid>();
        var eventIds = new HashSet<Guid>();
        foreach (var e in history)
        {
            if (e.Identity != identity || e.EventId == Guid.Empty || !eventIds.Add(e.EventId)
                || e.ReportId == Guid.Empty || e.Revision != checked(state.Revision + 1)
                || e.PreviousEventId != state.LastEventId || !ValidDigest(e.ReportDigest)
                || string.IsNullOrWhiteSpace(e.ActorSubject) || string.IsNullOrWhiteSpace(e.EvidenceRef))
                throw new InvalidOperationException("Invalid report history lineage.");
            var same = e.ReportId == state.ReportId && e.ReportDigest == state.ReportDigest;
            switch (e.Kind)
            {
                case Submitted when (state.State is Empty or Rejected) && reportIds.Add(e.ReportId)
                    && e.RejectionReason is null && e.PublicDigest is null:
                    break;
                case Approved when state.State == Submitted && same
                    && e.RejectionReason is null && ValidDigest(e.PublicDigest):
                    break;
                case Rejected when state.State == Submitted && same
                    && !string.IsNullOrWhiteSpace(e.RejectionReason) && e.PublicDigest is null:
                    break;
                case Published when state.State == Approved && same && e.RejectionReason is null
                    && ValidDigest(e.PublicDigest) && e.PublicDigest == state.PublicDigest:
                    break;
                default: throw new InvalidOperationException("Invalid report transition.");
            }
            state = new(identity,e.Revision,e.EventId,e.ReportId,e.ReportDigest,e.Kind,e.PublicDigest);
        }
        return state;
    }
}

public sealed record StagePerformanceFacts(bool ExactApprovedStage, bool EvidenceComplete,
    bool AllObligationsFulfilled, bool KpisReviewed, bool HumanApproval,
    bool ProjectStopped, bool HistoryComplete);

public static class StagePerformanceBoundary
{
    public static string? Blocker(StagePerformanceFacts f)
    {
        if (!f.HistoryComplete || !f.ExactApprovedStage || f.ProjectStopped)
            return "stage_review_unavailable";
        if (!f.EvidenceComplete || !f.AllObligationsFulfilled || !f.KpisReviewed)
            return "complete_performance_not_established";
        return f.HumanApproval ? null : "aineh_approval_required";
    }
}

public sealed record FinalReportFacts(IReadOnlyList<int> ApprovedStageSequences,
    IReadOnlyList<int> CompletedStageSequences, bool ExactApprovedPlan, bool HistoryComplete,
    bool OutcomesReviewed, bool KpisReviewed, bool SocialEffectsReviewed, bool PlanComparisonReviewed,
    bool OperationalSummaryReviewed, bool FinancialSummaryReviewed, bool EvidenceReviewed,
    bool HumanApproval, bool ProjectStopped);

public static class OperationalCloseoutBoundary
{
    public static string? Blocker(FinalReportFacts f)
    {
        if (!f.ExactApprovedPlan || !f.HistoryComplete || f.ProjectStopped)
            return "operational_closeout_unavailable";
        var approved = f.ApprovedStageSequences;
        var completed = f.CompletedStageSequences;
        if (approved.Count == 0 || approved.Any(x=>x<=0) || approved.Distinct().Count()!=approved.Count
            || completed.Distinct().Count()!=completed.Count || !approved.ToHashSet().SetEquals(completed))
            return "all_approved_stages_must_be_complete";
        if (!f.OutcomesReviewed || !f.KpisReviewed || !f.SocialEffectsReviewed || !f.PlanComparisonReviewed
            || !f.OperationalSummaryReviewed || !f.FinancialSummaryReviewed || !f.EvidenceReviewed)
            return "final_report_incomplete";
        return f.HumanApproval ? null : "aineh_approval_required";
    }
}

public sealed record FinancialSettlementFacts(bool HistoryComplete, bool AllFinancialObligationsResolved,
    bool ApprovedStartupClaimsPaid, bool AdvancesResolved, bool ReceiptsReconciled,
    bool PayoutsReconciled, bool DiscrepanciesResolved, bool ResidualFundsResolved,
    bool OrganizationApprovedReport, bool MoonVerifiedReport);

public static class FinancialSettlementBoundary
{
    // Independent of operational completion; no money movement or assumed settlement.
    public static string? Blocker(FinancialSettlementFacts f)
    {
        if (!f.HistoryComplete || !f.AllFinancialObligationsResolved || !f.ApprovedStartupClaimsPaid
            || !f.AdvancesResolved || !f.ReceiptsReconciled || !f.PayoutsReconciled
            || !f.DiscrepanciesResolved || !f.ResidualFundsResolved)
            return "financial_obligations_unresolved";
        if (!f.OrganizationApprovedReport) return "organization_settlement_approval_required";
        return f.MoonVerifiedReport ? null : "moon_settlement_verification_required";
    }
}

public sealed record ReportContributor(Guid ProjectId, string ContributorRef, bool ActualParticipationVerified);
public static class ReportNotificationBoundary
{
    // Returns identity references only; no phone guessing, sending, delivery claim or
    // consent inference. Delivery and unique report/contributor outbox still required.
    public static IReadOnlyList<string> Recipients(RecordedReportState report,
        IEnumerable<ReportContributor> candidates, bool AuthoritativeHistoryComplete)
    {
        if (report.State != ApprovedReportingBoundary.Published || report.ReportId is null
            || !ApprovedReportingBoundary.ValidDigest(report.PublicDigest) || !AuthoritativeHistoryComplete)
            throw new InvalidOperationException("Publication or contributor history not established.");
        return candidates.Where(c => c.ProjectId == report.Identity.ProjectId && c.ActualParticipationVerified
            && !string.IsNullOrWhiteSpace(c.ContributorRef)).Select(c=>c.ContributorRef)
            .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
}
