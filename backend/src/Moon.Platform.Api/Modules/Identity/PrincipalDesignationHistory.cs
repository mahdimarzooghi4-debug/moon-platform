namespace Moon.Platform.Api.Modules.Identity;

// Recorded lifecycle only: no role, authorization grant or effective-permission resolver.
public static class PrincipalDesignationKinds
{
    public const string Appointed = "APPOINTED";
    public const string Accepted = "ACCEPTED";
    public const string Revoked = "REVOKED";
}

public sealed class PrincipalDesignationEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ScopeKey { get; set; } = "";
    public Guid? OrganizationId { get; set; }
    public int Revision { get; set; }
    public Guid? PreviousEventId { get; set; }
    public string Kind { get; set; } = "";
    public Guid TargetUserId { get; set; }
    public string TargetSubject { get; set; } = "";
    public string ActorSubject { get; set; } = "";
    public string EvidenceRef { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset OccurredAtUtc { get; set; }
}

public sealed record RecordedPrincipalState(string ScopeKey, Guid? OrganizationId, int Revision,
    Guid? LastEventId, string State, Guid? RecordedUserId, string? RecordedSubject);

public static class PrincipalDesignationHistory
{
    public const string Vacant = "VACANT";
    public const string Pending = "PENDING_ACCEPTANCE";
    public const string Accepted = "ACCEPTED_RECORD";
    public static string OrganizationScope(Guid organizationId) => $"organization:{organizationId:D}";

    public static RecordedPrincipalState Replay(string scopeKey, Guid? organizationId,
        IEnumerable<PrincipalDesignationEvent> orderedHistory)
    {
        if (!ValidScope(scopeKey, organizationId))
            throw new InvalidOperationException("Invalid principal scope.");
        var state = new RecordedPrincipalState(scopeKey, organizationId, 0, null, Vacant, null, null);
        foreach (var e in orderedHistory)
        {
            if (e.ScopeKey != scopeKey || e.OrganizationId != organizationId || e.Id == Guid.Empty
                || e.Revision != checked(state.Revision + 1) || e.PreviousEventId != state.LastEventId
                || e.TargetUserId == Guid.Empty || string.IsNullOrWhiteSpace(e.TargetSubject)
                || string.IsNullOrWhiteSpace(e.ActorSubject) || string.IsNullOrWhiteSpace(e.EvidenceRef)
                || string.IsNullOrWhiteSpace(e.CorrelationId) || e.OccurredAtUtc.Offset != TimeSpan.Zero
                || e.OccurredAtUtc == default)
                throw new InvalidOperationException("Invalid principal history lineage.");

            bool sameTarget = e.TargetUserId == state.RecordedUserId && e.TargetSubject == state.RecordedSubject;
            state = e.Kind switch
            {
                PrincipalDesignationKinds.Appointed when state.State == Vacant =>
                    new(scopeKey, organizationId, e.Revision, e.Id, Pending, e.TargetUserId, e.TargetSubject),
                PrincipalDesignationKinds.Accepted when state.State == Pending && sameTarget
                    && e.ActorSubject == e.TargetSubject =>
                    new(scopeKey, organizationId, e.Revision, e.Id, Accepted, e.TargetUserId, e.TargetSubject),
                PrincipalDesignationKinds.Revoked when (state.State == Pending || state.State == Accepted) && sameTarget =>
                    new(scopeKey, organizationId, e.Revision, e.Id, Vacant, null, null),
                _ => throw new InvalidOperationException("Invalid principal designation transition.")
            };
        }
        return state;
    }

    private static bool ValidScope(string scopeKey, Guid? organizationId) =>
        organizationId is null ? scopeKey == "moon" :
        organizationId != Guid.Empty && (scopeKey == "aineh" || scopeKey == OrganizationScope(organizationId.Value));
}
