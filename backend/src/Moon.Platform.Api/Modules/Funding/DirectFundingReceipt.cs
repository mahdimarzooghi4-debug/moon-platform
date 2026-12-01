namespace Moon.Platform.Api.Modules.Funding;

// Observed, verified and reconciled organization-held receipt. Not Moon cash,
// a payment instruction, an invoice, a reservation or an accounting journal.
public sealed class DirectFundingReceipt
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ProjectId { get; init; }
    public Guid ProjectVersionId { get; init; }
    public Guid AssociationId { get; init; }
    public Guid OrganizationId { get; init; }
    public Guid AccountRef { get; init; }
    public Guid AccountVerificationEventId { get; init; }
    public Guid ContributorRef { get; init; }
    public string ContributorKind { get; init; } = "";
    public long AmountRial { get; init; }
    public DateTimeOffset ReceivedAtUtc { get; init; }
    public string TransactionFingerprint { get; init; } = "";
    public string EvidenceRef { get; init; } = "";
    public string ReconciliationEvidenceRef { get; init; } = "";
    public string ActorSubject { get; init; } = "";
    public Guid CommandId { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; }
}
