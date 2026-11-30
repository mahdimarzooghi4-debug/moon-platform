namespace Moon.Platform.Api.Modules.Projects;

// OA-01 storage foundation only. No runtime command creates these rows.
// The immutable first association is its own revision; a future approved
// reassignment workflow must extend history/current selection explicitly.
public sealed class ProjectReceivingOrganization
{
    public Guid ProjectId { get; init; }
    public Guid AssociationId { get; init; } = Guid.NewGuid();
    public Guid RegisteredOrganizationId { get; init; }
    public int ReviewedVersionNumber { get; init; }
    public string SelectedBySubject { get; init; } = string.Empty;
    public string CorrelationId { get; init; } = string.Empty;
    public DateTimeOffset SelectedAtUtc { get; init; }
}
