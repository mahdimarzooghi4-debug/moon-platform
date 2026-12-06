using System.ComponentModel.DataAnnotations;

namespace Moon.Platform.Api.Modules.CompanyRegistration;

// Intake only. No account, role, mobile, or representative transfer is performed.
public sealed class CompanyRepresentativeChange
{
    public Guid Id { get; init; }
    public Guid CompanyId { get; init; }
    [MaxLength(200)] public required string RequestedBySubject { get; init; }
    [MaxLength(100)] public required string FirstName { get; init; }
    [MaxLength(100)] public required string LastName { get; init; }
    [MaxLength(10)] public required string NationalId { get; init; }
    [MaxLength(11)] public required string Mobile { get; init; }
    [MaxLength(120)] public required string Position { get; init; }
    [MaxLength(2000)] public required string Reason { get; init; }
    public required byte[] RepresentativeLetter { get; init; }
    public DateTimeOffset RequestedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
