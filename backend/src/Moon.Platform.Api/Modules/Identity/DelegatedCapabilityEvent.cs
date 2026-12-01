namespace Moon.Platform.Api.Modules.Identity;

public sealed class DelegatedCapabilityEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ScopeKey { get; set; } = "";
    public Guid? OrganizationId { get; set; }
    public Guid TargetUserId { get; set; }
    public string TargetSubject { get; set; } = "";
    public string Operation { get; set; } = "";
    public int Revision { get; set; }
    public Guid? PreviousEventId { get; set; }
    public string Kind { get; set; } = "";
    public Guid ActorAcceptanceEventId { get; set; }
    public string ActorSubject { get; set; } = "";
    public string CorrelationId { get; set; } = "";
    public DateTimeOffset OccurredAtUtc { get; set; }
}

public sealed record DelegatedCapabilityState(int Revision, Guid? LastEventId, bool Granted,
    DateTimeOffset? GrantedAtUtc);

public static class DelegatedCapabilityHistory
{
    public const string Grant = "GRANTED";
    public const string Revoke = "REVOKED";
    public static string? Panel(string scope, Guid? org) =>
        org is null ? scope == "moon" ? "moon" : null :
        org == Guid.Empty ? null : scope == "aineh" ? "aineh" :
        scope == PrincipalDesignationHistory.OrganizationScope(org.Value) ? "organization" : null;

    public static DelegatedCapabilityState Replay(string scope, Guid? org, Guid user, string operation,
        IEnumerable<DelegatedCapabilityEvent> rows)
    {
        var panel = Panel(scope,org);
        if (panel is null || user == Guid.Empty || !PrincipalCapabilityBoundary.IsDelegable(panel,operation))
            throw new InvalidOperationException("Invalid delegation scope or operation.");
        var state = new DelegatedCapabilityState(0,null,false,null);
        var ids = new HashSet<Guid>();
        string? targetSubject = null;
        foreach (var e in rows)
        {
            if (e.ScopeKey != scope || e.OrganizationId != org || e.TargetUserId != user || e.Operation != operation
                || e.Id == Guid.Empty || !ids.Add(e.Id) || e.ActorAcceptanceEventId == Guid.Empty
                || e.Revision != checked(state.Revision+1) || e.PreviousEventId != state.LastEventId
                || string.IsNullOrWhiteSpace(e.TargetSubject) || string.IsNullOrWhiteSpace(e.ActorSubject)
                || e.ActorSubject == e.TargetSubject || (targetSubject is not null && targetSubject != e.TargetSubject)
                || string.IsNullOrWhiteSpace(e.CorrelationId) || e.OccurredAtUtc == default
                || e.OccurredAtUtc.Offset != TimeSpan.Zero)
                throw new InvalidOperationException("Invalid delegation lineage.");
            targetSubject = e.TargetSubject;
            state = e.Kind switch
            {
                Grant when !state.Granted => new(e.Revision,e.Id,true,e.OccurredAtUtc),
                Revoke when state.Granted => new(e.Revision,e.Id,false,null),
                _ => throw new InvalidOperationException("Invalid delegation transition.")
            };
        }
        return state;
    }
}
