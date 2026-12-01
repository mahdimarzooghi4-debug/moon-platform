using System.Numerics;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record ReconciledContributorShare(string ContributorRef, long ContributionRial);
public sealed record ExactResidualShare(string ContributorRef, BigInteger Numerator, BigInteger Denominator)
{
    public long? WholeRial => Numerator % Denominator == 0 ? checked((long)(Numerator / Denominator)) : null;
}
public sealed record ResidualShareSnapshot(Guid ProjectId, Guid OrganizationId, Guid StopAuditId,
    string ReconciliationEvidenceRef, long TotalRaisedRial, long DistributableRial, bool HistoryComplete,
    bool ObligationsResolved, IReadOnlyList<ReconciledContributorShare> Contributors);

// DEC-0008 decision 33. Exact fractions; no invented rounding/residual allocation.
// Caller must use authoritative reconciled contributor totals and distributable funds.
public static class ResidualShareBoundary
{
    public static IReadOnlyList<ExactResidualShare> Calculate(ResidualShareSnapshot s)
    {
        if (s.ProjectId == Guid.Empty || s.OrganizationId == Guid.Empty || s.StopAuditId == Guid.Empty
            || string.IsNullOrWhiteSpace(s.ReconciliationEvidenceRef) || !s.HistoryComplete || !s.ObligationsResolved
            || s.TotalRaisedRial <= 0 || s.DistributableRial < 0 || s.DistributableRial > s.TotalRaisedRial
            || s.Contributors.Count == 0 || s.Contributors.Any(c=>string.IsNullOrWhiteSpace(c.ContributorRef) || c.ContributionRial <= 0)
            || s.Contributors.Select(c=>c.ContributorRef).Distinct(StringComparer.Ordinal).Count()!=s.Contributors.Count)
            throw new InvalidOperationException("Residual share evidence incomplete or inconsistent.");
        if (s.Contributors.Aggregate(BigInteger.Zero,(sum,c)=>sum+c.ContributionRial)!=s.TotalRaisedRial)
            throw new InvalidOperationException("Contributor totals do not reconcile.");
        return s.Contributors.OrderBy(c=>c.ContributorRef,StringComparer.Ordinal).Select(c=>
        {
            var n=(BigInteger)c.ContributionRial*s.DistributableRial;
            var d=(BigInteger)s.TotalRaisedRial;
            var gcd=BigInteger.GreatestCommonDivisor(n,d);
            return new ExactResidualShare(c.ContributorRef,n/gcd,d/gcd);
        }).ToArray();
    }
}

public static class ResidualInstructionKinds
{
    public const string Return = "RETURN";
    public const string Transfer = "TRANSFER";
    public const string DelegateAineh = "DELEGATE_AINEH";
    public const string OrganizationDiscretion = "ORGANIZATION_DISCRETION";
}

public sealed record ResidualInstructionFacts(Guid SourceProjectId, Guid SourceOrganizationId,
    string ContributorRef, string Kind, long? ExactPayableRial, bool StoppageVerified,
    bool ReconciliationVerified, bool NotificationVerified, bool DeadlineVerified,
    DateTimeOffset? DecisionDeadlineUtc, DateTimeOffset ObservedAtUtc, bool ExistingInstruction,
    bool ContributorIdentityVerified, bool ExplicitAinehDelegation, bool LegalDispositionVerified,
    Guid? DestinationProjectId, Guid? DestinationOrganizationId, long? DestinationRemainingCapacityRial,
    bool DestinationAdmissionVerified);

// Deadline adapter must derive the owner-approved five-day deadline from
// authoritative notification/publication evidence and the approved time semantics.
// No arbitrary late-response, failed notification or rounding rule is assumed.
public static class ResidualInstructionBoundary
{
    public const int DecisionWindowDays = 5;

    public static string? Blocker(ResidualInstructionFacts f)
    {
        if (f.SourceProjectId==Guid.Empty || f.SourceOrganizationId==Guid.Empty
            || string.IsNullOrWhiteSpace(f.ContributorRef) || !f.StoppageVerified || !f.ReconciliationVerified)
            return "residual_evidence_required";
        if (f.ExactPayableRial is not > 0)
            return "exact_payable_share_required";
        if (!f.NotificationVerified || !f.DeadlineVerified || f.DecisionDeadlineUtc is not DateTimeOffset deadline
            || deadline == default || deadline.Offset!=TimeSpan.Zero || f.ObservedAtUtc==default || f.ObservedAtUtc.Offset!=TimeSpan.Zero)
            return "verified_notification_deadline_required";
        if (f.ExistingInstruction) return "instruction_already_recorded";
        // DEC-0008 leaves the exact five-day boundary and late-response legal
        // treatment open. Do not silently classify equality as either choice or expiry.
        if (f.ObservedAtUtc==deadline)
            return "deadline_boundary_policy_required";
        if (f.Kind==ResidualInstructionKinds.OrganizationDiscretion)
        {
            if (f.ObservedAtUtc<deadline || !f.LegalDispositionVerified)
                return "organization_disposition_not_authorized";
            return f.DestinationProjectId is null && f.DestinationOrganizationId is null
                && f.DestinationRemainingCapacityRial is null ? null : "unexpected_destination";
        }
        // At the exact deadline, do not guess boundary/late-response policy.
        if (f.ObservedAtUtc>deadline) return "decision_window_closed";
        if (!f.ContributorIdentityVerified) return "contributor_identity_required";
        if (f.Kind is ResidualInstructionKinds.Return or ResidualInstructionKinds.DelegateAineh)
            return f.DestinationProjectId is null && f.DestinationOrganizationId is null
                && f.DestinationRemainingCapacityRial is null ? null : "unexpected_destination";
        if (f.Kind!=ResidualInstructionKinds.Transfer) return "invalid_instruction";
        return TransferBlocker(f);
    }

    // Separate path for Aineh's eventual selection under an existing explicit delegation.
    // Does not authorize the delegation itself or assume it expires at the contributor deadline.
    public static string? DelegatedSelectionBlocker(ResidualInstructionFacts f)
    {
        if (f.SourceProjectId==Guid.Empty || f.SourceOrganizationId==Guid.Empty || string.IsNullOrWhiteSpace(f.ContributorRef)
            || !f.StoppageVerified || !f.ReconciliationVerified || !f.ExplicitAinehDelegation
            || f.Kind!=ResidualInstructionKinds.Transfer || f.ExactPayableRial is not > 0)
            return "verified_delegation_required";
        return TransferBlocker(f);
    }

    private static string? TransferBlocker(ResidualInstructionFacts f)
    {
        if (f.DestinationProjectId is not Guid destination || destination==Guid.Empty || destination==f.SourceProjectId
            || f.DestinationOrganizationId!=f.SourceOrganizationId)
            return "same_organization_destination_required";
        if (!f.DestinationAdmissionVerified || f.DestinationRemainingCapacityRial is not long available
            || available < f.ExactPayableRial!.Value)
            return "destination_capacity_not_verified";
        return null;
    }
}

// Tax-certificate correction is a separate legally governed record, not a
// certificate issuer or a computation of the tax benefit.
public sealed record CertificateDispositionFacts(bool ActualDispositionReconciled,
    bool LegalAuthorityVerified, bool ApplicableTaxTreatmentVerified, bool OriginalCertificateHistoryVerified,
    bool DuplicateIssuanceExcluded);
public static class CertificateDispositionBoundary
{
    public static string? Blocker(CertificateDispositionFacts f) =>
        f.ActualDispositionReconciled && f.LegalAuthorityVerified && f.ApplicableTaxTreatmentVerified
        && f.OriginalCertificateHistoryVerified && f.DuplicateIssuanceExcluded
            ? null : "certificate_disposition_not_verified";
}
