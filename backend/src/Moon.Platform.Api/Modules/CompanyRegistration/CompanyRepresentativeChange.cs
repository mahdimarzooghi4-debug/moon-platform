using System.ComponentModel.DataAnnotations;

namespace Moon.Platform.Api.Modules.CompanyRegistration;

// Review is distinct from account activation and access transfer.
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
    [MaxLength(32)] public string Status { get; set; } = "submitted";
    [MaxLength(200)] public string? ReviewedBySubject { get; set; }
    [MaxLength(2000)] public string? ReviewReason { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public Guid? ReviewCommandId { get; set; }
}
