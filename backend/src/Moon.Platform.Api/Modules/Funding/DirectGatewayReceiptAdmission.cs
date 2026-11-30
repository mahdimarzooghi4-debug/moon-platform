using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Funding;

// The integration resolves the saved provider order by the Moon reservation ID,
// then verifies the transaction and reads reconciliation evidence server-side.
public interface IDirectGatewayReceiptSource
{
    Task<DirectGatewayReceiptEvidence?> ReadAsync(Guid reservationId, CancellationToken ct);
}

public sealed record DirectGatewayReceiptEvidence(
    Guid ReservationId,
    string ExpectedOrderReference,
    string VerifiedOrderReference,
    string ExpectedMerchantReference,
    string VerifiedMerchantReference,
    Guid ReceivingAccountRef,
    long AmountRial,
    string Currency,
    DateTimeOffset ReceivedAtUtc,
    bool Verified,
    string TransactionFingerprint,
    string VerificationEvidenceRef,
    string? ReconciliationEvidenceRef);

public sealed class DirectGatewayReceiptAdmission(IDirectGatewayReceiptSource source) : IDirectReceiptAdmission
{
    public async Task<VerifiedDirectReceipt?> VerifyAsync(ClaimsPrincipal caller,
        RecordDirectReceiptCommand command, MoonDbContext db, CancellationToken ct)
    {
        var actor = caller.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(actor)) return null;

        var reservation = await db.DirectContributionReservations.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == command.EvidenceId && row.ProjectId == command.ProjectId
            && row.ProjectVersionId == command.ExpectedVersionId && row.AssociationId == command.ExpectedAssociationId
            && row.OrganizationId == command.OrganizationId, ct);
        if (reservation is null) return null;

        var evidence = await source.ReadAsync(reservation.Id, ct);
        return Match(reservation, evidence, actor);
    }

    public static VerifiedDirectReceipt? Match(DirectContributionReservation reservation,
        DirectGatewayReceiptEvidence? evidence, string actor)
    {
        if (evidence is null || !evidence.Verified || evidence.ReservationId != reservation.Id
            || string.IsNullOrWhiteSpace(evidence.ExpectedOrderReference)
            || !string.Equals(evidence.ExpectedOrderReference, evidence.VerifiedOrderReference, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(evidence.ExpectedMerchantReference)
            || !string.Equals(evidence.ExpectedMerchantReference, evidence.VerifiedMerchantReference, StringComparison.Ordinal)
            || evidence.ReceivingAccountRef != reservation.AccountRef
            || evidence.AmountRial != reservation.AmountRial || evidence.Currency != "IRR"
            || evidence.ReceivedAtUtc.Offset != TimeSpan.Zero || evidence.ReceivedAtUtc < reservation.ReservedAtUtc
            || evidence.TransactionFingerprint is not { Length: 64 }
            || !evidence.TransactionFingerprint.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f')
            || string.IsNullOrWhiteSpace(evidence.VerificationEvidenceRef)
            || string.IsNullOrWhiteSpace(evidence.ReconciliationEvidenceRef))
            return null;

        return new VerifiedDirectReceipt(reservation.Id, reservation.ProjectId, reservation.OrganizationId,
            reservation.ProjectVersionId, reservation.AssociationId, reservation.AccountRef,
            reservation.AccountVerificationEventId, reservation.ContributorRef, reservation.ContributorKind,
            evidence.AmountRial, evidence.ReceivedAtUtc, evidence.TransactionFingerprint,
            evidence.VerificationEvidenceRef, evidence.ReconciliationEvidenceRef, actor,
            IndividualReservationId: reservation.ContributorKind == "INDIVIDUAL" ? reservation.Id : null);
    }
}
