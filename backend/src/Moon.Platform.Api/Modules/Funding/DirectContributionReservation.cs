namespace Moon.Platform.Api.Modules.Funding;

public sealed class DirectContributionReservation
{
    public Guid Id { get; init; }
    public Guid ProjectId { get; init; }
    public Guid ProjectVersionId { get; init; }
    public Guid AssociationId { get; init; }
    public Guid OrganizationId { get; init; }
    public Guid AccountRef { get; init; }
    public Guid AccountVerificationEventId { get; init; }
    public Guid ContributorRef { get; init; }
    public string ContributorKind { get; init; } = "";
    public long AmountRial { get; init; }
    public DateTimeOffset FundingClosesAtUtc { get; init; }
    public DateTimeOffset ReservedAtUtc { get; init; }
    public string EvidenceRef { get; init; } = "";
}

public sealed class DirectReservationResolution
{
    public Guid ReservationId { get; init; }
    public Guid CommandId { get; init; }
    public Guid? ReceiptId { get; init; }
    public string EvidenceRef { get; init; } = "";
    public string ActorSubject { get; init; } = "";
    public DateTimeOffset ResolvedAtUtc { get; init; }
}
