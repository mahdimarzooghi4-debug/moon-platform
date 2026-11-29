namespace Moon.Platform.Api.Modules.Funding;

// Pure technical guard; inputs must be supplied from authoritative receipts and
// reservations within the same future funding transaction, not by a client.
public sealed record FundingCapacitySnapshot(long ApprovedTargetRial, long VerifiedReconciledRial,
    long PendingReservedRial, bool HistoryComplete, bool PublicationConfirmed, bool OfficialAccountReady);
public sealed record FundingCapacityResult(string Code, long? RemainingRial, long? ObservedExcessRial)
{
    public bool Allowed => Code == "allowed";
}

public static class FundingCapacityBoundary
{
    // DEC-0009: 10,000 toman minimum; 5,000 toman increments (IRR storage).
    public const long MinimumContributionRial = 100_000;
    public const long ContributionIncrementRial = 50_000;

    public static FundingCapacityResult Check(FundingCapacitySnapshot snapshot, long proposedRial)
    {
        if (snapshot.ApprovedTargetRial <= 0 || snapshot.VerifiedReconciledRial < 0
            || snapshot.PendingReservedRial < 0 || proposedRial <= 0)
            return new("invalid_funding_amount", null, null);
        if (!snapshot.HistoryComplete)
            return new("funding_history_unverified", null, null);
        if (snapshot.VerifiedReconciledRial > snapshot.ApprovedTargetRial)
            return new("observed_excess_requires_refund", 0,
                snapshot.VerifiedReconciledRial - snapshot.ApprovedTargetRial);
        var available = snapshot.ApprovedTargetRial - snapshot.VerifiedReconciledRial;
        var remaining = snapshot.PendingReservedRial >= available ? 0 : available - snapshot.PendingReservedRial;
        if (!snapshot.PublicationConfirmed || !snapshot.OfficialAccountReady)
            return new("funding_not_ready", remaining, 0);
        if (proposedRial < MinimumContributionRial)
            return new("contribution_below_minimum", remaining, 0);
        if (proposedRial % ContributionIncrementRial != 0)
            return new("contribution_increment_invalid", remaining, 0);
        if (proposedRial > remaining)
            return new("funding_capacity_exceeded", remaining, 0);
        return new("allowed", remaining, 0);
    }
}
