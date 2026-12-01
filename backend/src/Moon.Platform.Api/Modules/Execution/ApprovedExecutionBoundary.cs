using Moon.Platform.Api.Modules.Projects;
using System.Globalization;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record RelativeStageTerm(int Sequence, int FirstDay, int LastDay);
public sealed record ScheduledStage(int Sequence, DateOnly StartDate, DateOnly EndDate);

// Day one is the official start date. These are calendar dates, not UTC
// timestamps; the future scheduler must resolve the approved local calendar
// and timezone before generating notification times.
public static class ApprovedExecutionSchedule
{
    public static IReadOnlyList<ScheduledStage> Build(DateOnly officialStart, IReadOnlyList<RelativeStageTerm> terms)
    {
        if (officialStart == default || terms.Count == 0)
            throw new InvalidOperationException("Official date and explicit stage terms required.");
        var result = new List<ScheduledStage>(terms.Count);
        for (int i = 0; i < terms.Count; i++)
        {
            var t = terms[i];
            if (t.Sequence != i + 1 || t.FirstDay <= 0 || t.LastDay < t.FirstDay)
                throw new InvalidOperationException("Invalid approved stage sequence or relative dates.");
            result.Add(new ScheduledStage(t.Sequence, officialStart.AddDays(t.FirstDay - 1),
                officialStart.AddDays(t.LastDay - 1)));
        }
        return result;
    }

    // DEC-0008/27 and EP-01a: a relative stage term is an explicitly
    // recorded positive calendar-day index, day one = official start.
    // Only whole decimal day indices (ASCII/Persian/Arabic digits) are
    // supported by this technical encoding. Never infer from calendar dates,
    // prose, durations expressed in another unit or missing values.
    public static IReadOnlyList<RelativeStageTerm>? ReadApprovedTerms(IReadOnlyList<ProposedStageTerms>? stages)
    {
        if (stages is null || stages.Count == 0) return null;
        var result = new List<RelativeStageTerm>(stages.Count);
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            if (stage.Number != i + 1 || !TryDay(stage.ProposedStart, out var first)
                || !TryDay(stage.ProposedEnd, out var last) || last < first) return null;
            result.Add(new(stage.Number, first, last));
        }
        return result;
    }

    private static bool TryDay(string? text, out int day)
    {
        day = 0;
        if (string.IsNullOrEmpty(text) || text.Length > 10) return false;
        var digits = new char[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            digits[i] = c switch
            {
                >= '0' and <= '9' => c,
                >= '۰' and <= '۹' => (char)('0' + c - '۰'),
                >= '٠' and <= '٩' => (char)('0' + c - '٠'),
                _ => '\0'
            };
            if (digits[i] == '\0') return false;
        }
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out day) && day > 0;
    }

    // No inference of delay from missing evidence; actual completion must be
    // supplied by the authoritative stage lifecycle.
    public static bool IsDelayed(ScheduledStage stage, DateOnly asOf, DateOnly? actualCompletion) =>
        (actualCompletion ?? asOf) > stage.EndDate;
}

// The caller must provide bank-reconciled facts and exact approved plan lineage
// in a single transaction. Not a fundraising deadline calculator: calendar
// month semantics and in-flight payment resolution are handled by FP-03.
public sealed record ExecutionStartFacts(long ApprovedBudgetRial, long VerifiedReconciledRial,
    bool HistoryComplete, bool PublicationConfirmed, bool FundingClosed, bool PendingResolved,
    bool ShortfallRedesignRequired, bool ShortfallRedesignApproved, bool ExactApprovedPlan,
    bool ReceivingOrganizationLocked, bool ExcessResolved);

public static class ExecutionStartBoundary
{
    public static string? Blocker(ExecutionStartFacts facts)
    {
        if (!facts.HistoryComplete || !facts.PendingResolved || !facts.ExcessResolved)
            return "funding_history_unresolved";
        if (!facts.PublicationConfirmed || !facts.FundingClosed || !facts.ReceivingOrganizationLocked)
            return "funding_not_closed";
        if (!facts.ExactApprovedPlan)
            return "approved_plan_required";
        if (facts.ApprovedBudgetRial <= 0 || facts.VerifiedReconciledRial <= 0)
            return "positive_funded_plan_required";
        if (facts.ShortfallRedesignRequired && !facts.ShortfallRedesignApproved)
            return "shortfall_redesign_approval_required";
        if (facts.ApprovedBudgetRial != facts.VerifiedReconciledRial)
            return "approved_budget_funding_mismatch";
        return null;
    }
}

public sealed record AdvanceAuthorizationFacts(Guid ProjectId, Guid ApprovedVersionId, Guid TermId,
    Guid? StageId, long ApprovedTermRial, long PreviouslyAuthorizedForTermRial,
    long ApprovedProjectBudgetRial, long TotalAllocatedProjectRial, long AvailableUnallocatedRial,
    bool StartAuthorized, bool ExactApprovedTerms, bool ConditionsVerified, bool AinehAuthorized,
    bool HistoryComplete, bool Stopped);

// No payment or global offset formula. The available amount and prior allocations
// must include pending authorizations and follow the actual approved advance terms.
public static class AdvanceAuthorizationBoundary
{
    public static string? Blocker(AdvanceAuthorizationFacts facts, long requestedRial)
    {
        if (facts.ProjectId == Guid.Empty || facts.ApprovedVersionId == Guid.Empty || facts.TermId == Guid.Empty
            || facts.StageId == Guid.Empty || requestedRial <= 0 || facts.ApprovedTermRial <= 0
            || facts.ApprovedProjectBudgetRial <= 0 || facts.PreviouslyAuthorizedForTermRial < 0
            || facts.TotalAllocatedProjectRial < 0 || facts.AvailableUnallocatedRial < 0)
            return "invalid_advance_facts";
        if (!facts.HistoryComplete || facts.Stopped)
            return "advance_unavailable";
        if (!facts.StartAuthorized)
            return "formal_start_required";
        if (!facts.ExactApprovedTerms || !facts.ConditionsVerified || !facts.AinehAuthorized)
            return "advance_authorization_required";
        if (facts.ApprovedTermRial > facts.ApprovedProjectBudgetRial
            || facts.PreviouslyAuthorizedForTermRial > facts.ApprovedTermRial
            || facts.TotalAllocatedProjectRial > facts.ApprovedProjectBudgetRial
            || facts.PreviouslyAuthorizedForTermRial > facts.TotalAllocatedProjectRial)
            return "advance_history_inconsistent";
        if (requestedRial > facts.ApprovedTermRial - facts.PreviouslyAuthorizedForTermRial
            || requestedRial > facts.ApprovedProjectBudgetRial - facts.TotalAllocatedProjectRial
            || requestedRial > facts.AvailableUnallocatedRial)
            return "advance_capacity_exceeded";
        return null;
    }
}
