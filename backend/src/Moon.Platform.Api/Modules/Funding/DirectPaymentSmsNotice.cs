using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

// Only an authoritative receipt admission may supply this evidence. Never accept it from a public HTTP body.
public sealed record PaymentConfirmationEvidence(string BankReference, string? PayerMobile)
{
    internal static bool ValidReference(string? reference) => reference is { Length: >0 and <=200 }
        && reference.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    internal static PaymentConfirmationEvidence? FromGateway(DirectGatewayReceiptEvidence evidence,DirectGatewayOrder order)
    {
        var reference=evidence.FinalBankReference;
        if(!ValidReference(reference)||reference==order.OrderReference||reference==order.MerchantReference
            ||reference==evidence.TransactionFingerprint||reference==evidence.VerificationEvidenceRef
            ||reference==evidence.ReconciliationEvidenceRef)return null;
        return new(reference!,evidence.VerifiedPayerMobile);
    }
}

public static class DirectPaymentSmsNotice
{
    internal const string AggregateType = "direct_receipt";
    internal static string DeduplicationKey(Guid receiptId) => $"DirectPaymentConfirmationSms:{receiptId:D}";
    internal static async Task RecordAsync(MoonDbContext db,DirectFundingReceipt receipt,VerifiedDirectReceipt proof,
        RegisteredIndividualContact? contact,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||receipt.Id==Guid.Empty||receipt.CommandId==Guid.Empty)
            throw new InvalidOperationException("Receipt transaction required.");
        var evidence=proof.PaymentSms;
        string? mobile=null;
        if(evidence is not null&&PaymentConfirmationEvidence.ValidReference(evidence.BankReference)
            &&evidence.BankReference!=receipt.TransactionFingerprint&&evidence.BankReference!=receipt.EvidenceRef
            &&evidence.BankReference!=receipt.ReconciliationEvidenceRef)
        {
            if(receipt.ContributorKind=="INDIVIDUAL"&&proof.IndividualReservationId is not null
                &&contact is not null&&!contact.SourceRef.StartsWith(IndividualReceiptContact.ManualBankSourcePrefix,StringComparison.Ordinal)
                &&(evidence.PayerMobile is null||evidence.PayerMobile==contact.Mobile))mobile=contact.Mobile;
            if(receipt.ContributorKind=="COMPANY")mobile=evidence.PayerMobile;
        }
        // Missing or mismatched delivery evidence does not erase a valid financial receipt.
        if(mobile is not null&&KeycloakAccountClient.NormalizeMobile(mobile)==mobile)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO moon.direct_payment_sms_evidence ("ReceiptId","Mobile","BankReference")
                VALUES ({receipt.Id},{mobile},{evidence!.BankReference})
                """,ct);
        }
        await new OutboxWriter(db).EnqueueAsync(new(PaymentConfirmationSmsNotice.EventType,AggregateType,
            receipt.Id.ToString("D"),DeduplicationKey(receipt.Id),"{}",receipt.CommandId.ToString("D"),receipt.ReceivedAtUtc),ct);
    }
}
