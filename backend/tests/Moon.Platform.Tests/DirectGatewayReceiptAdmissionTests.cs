using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class DirectGatewayReceiptAdmissionTests
{
    private static readonly DateTimeOffset Reserved = new(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);

    private static DirectContributionReservation Reservation() => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = Guid.NewGuid(),
        ProjectVersionId = Guid.NewGuid(),
        OrganizationId = Guid.NewGuid(),
        AssociationId = Guid.NewGuid(),
        AccountRef = Guid.NewGuid(),
        AccountVerificationEventId = Guid.NewGuid(),
        ContributorRef = Guid.NewGuid(),
        ContributorKind = "INDIVIDUAL",
        ReservedAtUtc = Reserved,
        AmountRial = 100_000
    };

    private static DirectGatewayReceiptEvidence Evidence(DirectContributionReservation reservation) =>
        new(reservation.Id, "saved-order", "saved-merchant",
            reservation.AccountRef, reservation.AmountRial, "IRR", Reserved.AddMinutes(1), true,
            new string('a', 64), "test-verification", "test-reconciliation");

    private static DirectGatewayOrder SavedOrder(DirectContributionReservation reservation) =>
        new(reservation.Id, "saved-order", "saved-merchant");

    [Fact]
    public void EvidenceCannotUseAnOrderSavedForAnotherReservation()
    {
        var reservation = Reservation();
        var otherOrder = SavedOrder(Reservation());
        Assert.Null(DirectGatewayReceiptAdmission.Match(reservation, otherOrder, Evidence(reservation), "fixture"));
    }

    [Fact]
    public void VerifiedAndReconciledEvidenceUsesSavedProjectAndContributor()
    {
        var reservation = Reservation();
        var evidence = Evidence(reservation);
        var receipt = Assert.IsType<VerifiedDirectReceipt>(DirectGatewayReceiptAdmission.Match(reservation, SavedOrder(reservation), evidence, "fixture"));
        Assert.Equal(reservation.Id, receipt.IndividualReservationId);
        Assert.Equal(reservation.ProjectId, receipt.ProjectId);
        Assert.Equal(reservation.ProjectVersionId, receipt.ProjectVersionId);
        Assert.Equal(reservation.AssociationId, receipt.AssociationId);
        Assert.Equal(reservation.OrganizationId, receipt.OrganizationId);
        Assert.Equal(reservation.AccountVerificationEventId, receipt.AccountVerificationEventId);
        Assert.Equal(reservation.ContributorRef, receipt.ContributorRef);
        Assert.Equal(reservation.AmountRial, receipt.AmountRial);
        Assert.Equal(evidence.TransactionFingerprint, receipt.TransactionFingerprint);
    }

    [Fact]
    public void SmsReferenceMustBeFinalBankReferenceNotOrderOrMerchantOrFingerprint()
    {
        var reservation=Reservation();var order=SavedOrder(reservation);var evidence=Evidence(reservation);
        Assert.Null(DirectGatewayReceiptAdmission.Match(reservation,order,evidence,"fixture")!.PaymentSms);
        foreach(var invalid in new[]{order.OrderReference,order.MerchantReference,evidence.TransactionFingerprint,"bad reference"})
            Assert.Null(DirectGatewayReceiptAdmission.Match(reservation,order,evidence with {FinalBankReference=invalid},"fixture")!.PaymentSms);
        var proof=DirectGatewayReceiptAdmission.Match(reservation,order,evidence with
            {FinalBankReference="9876543210",VerifiedPayerMobile="09123456789"},"fixture");
        Assert.Equal("9876543210",proof!.PaymentSms!.BankReference);
        Assert.Equal("09123456789",proof.PaymentSms.PayerMobile);
    }

    [Fact]
    public void UnconfirmedUnreconciledOrMismatchedProviderEvidenceDoesNotProduceReceipt()
    {
        var reservation = Reservation();
        var evidence = Evidence(reservation);
        DirectGatewayReceiptEvidence?[] rejected =
        [
            null,
            evidence with { Verified = false },
            evidence with { ReconciliationEvidenceRef = null },
            evidence with { ReservationId = Guid.NewGuid() },
            evidence with { VerifiedOrderReference = "other-order" },
            evidence with { VerifiedMerchantReference = "other-merchant" },
            evidence with { ReceivingAccountRef = Guid.NewGuid() },
            evidence with { AmountRial = reservation.AmountRial + 1 },
            evidence with { Currency = "IRT" },
            evidence with { ReceivedAtUtc = Reserved.AddMinutes(-1) },
            evidence with { TransactionFingerprint = "invalid" }
        ];
        Assert.All(rejected, candidate =>
            Assert.Null(DirectGatewayReceiptAdmission.Match(reservation, SavedOrder(reservation), candidate, "fixture")));
    }
}
