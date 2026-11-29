namespace Moon.Platform.Api.Modules.Funding;

// Opaque reference to a protected account record, not an account number,
// credential or evidence of ownership. A future real adapter resolves it.
public sealed class OfficialAccountEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
    public int Revision { get; set; }
    public Guid? PreviousEventId { get; set; }
    public string Kind { get; set; } = "";
    public Guid AccountRef { get; set; }
    public string ActorSubject { get; set; } = "";
    public string EvidenceRef { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset OccurredAtUtc { get; set; }
}

public sealed record RecordedOfficialAccount(Guid OrganizationId, int Revision, Guid? LastEventId,
    Guid? RegistrationEventId, Guid? AccountRef, Guid? VerificationEventId)
{
    // A historical verification record is not a live bank-readiness decision.
    public bool HasRecordedVerification => VerificationEventId is not null;
}

public static class OfficialAccountHistory
{
    public const string Registered = "REGISTERED";
    public const string Verified = "VERIFIED";

    public static RecordedOfficialAccount Replay(Guid organizationId, IEnumerable<OfficialAccountEvent> history)
    {
        if (organizationId == Guid.Empty) throw new InvalidOperationException("Invalid organization.");
        var current = new RecordedOfficialAccount(organizationId, 0, null, null, null, null);
        foreach (var e in history)
        {
            if (e.OrganizationId != organizationId || e.Id == Guid.Empty || e.AccountRef == Guid.Empty
                || e.Revision != checked(current.Revision + 1) || e.PreviousEventId != current.LastEventId
                || string.IsNullOrWhiteSpace(e.ActorSubject) || string.IsNullOrWhiteSpace(e.EvidenceRef)
                || string.IsNullOrWhiteSpace(e.CorrelationId) || e.OccurredAtUtc == default
                || e.OccurredAtUtc.Offset != TimeSpan.Zero)
                throw new InvalidOperationException("Invalid official account lineage.");
            current = e.Kind switch
            {
                Registered => new(organizationId, e.Revision, e.Id, e.Id, e.AccountRef, null),
                Verified when current.RegistrationEventId is not null && !current.HasRecordedVerification
                    && current.AccountRef == e.AccountRef =>
                    current with { Revision = e.Revision, LastEventId = e.Id, VerificationEventId = e.Id },
                _ => throw new InvalidOperationException("Invalid official account transition.")
            };
        }
        return current;
    }
}
