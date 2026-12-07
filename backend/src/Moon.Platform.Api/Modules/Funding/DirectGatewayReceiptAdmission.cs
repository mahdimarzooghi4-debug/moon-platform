using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Moon.Platform.Api.Common.Auditing;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Funding;

// The integration resolves the saved provider order by the Moon reservation ID,
// then verifies the transaction and reads reconciliation evidence server-side.
public interface IDirectGatewayReceiptSource
{
    Task<DirectGatewayReceiptEvidence?> ReadAsync(DirectGatewayOrder order, CancellationToken ct);
}

public sealed record DirectGatewayReceiptEvidence(
    Guid ReservationId,
    string VerifiedOrderReference,
    string VerifiedMerchantReference,
    Guid ReceivingAccountRef,
    long AmountRial,
    string Currency,
    DateTimeOffset ReceivedAtUtc,
    bool Verified,
    string TransactionFingerprint,
    string VerificationEvidenceRef,
    string? ReconciliationEvidenceRef,
    string? FinalBankReference = null,
    string? VerifiedPayerMobile = null);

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

        var order = await DirectGatewayOrderStore.ReadAsync(db, reservation, ct);
        if (order is null) return null;

        var evidence = await source.ReadAsync(order, ct);
        return Match(reservation, order, evidence, actor);
    }

    public static VerifiedDirectReceipt? Match(DirectContributionReservation reservation, DirectGatewayOrder order,
        DirectGatewayReceiptEvidence? evidence, string actor)
    {
        if (evidence is null || !evidence.Verified || evidence.ReservationId != reservation.Id
            || order.ReservationId != reservation.Id || !DirectGatewayOrderStore.Valid(order)
            || !string.Equals(order.OrderReference, evidence.VerifiedOrderReference, StringComparison.Ordinal)
            || !string.Equals(order.MerchantReference, evidence.VerifiedMerchantReference, StringComparison.Ordinal)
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
            IndividualReservationId: reservation.ContributorKind == "INDIVIDUAL" ? reservation.Id : null,
            GatewayReservationId: reservation.Id,
            PaymentSms: PaymentConfirmationEvidence.FromGateway(evidence, order));
    }
}

public sealed record DirectGatewayOrder(Guid ReservationId, string OrderReference, string MerchantReference);

// Called only by the server after the provider accepts order creation.
// A binding cannot be reassigned or replaced by a callback.
public sealed class DirectGatewayOrderStore(MoonDbContext db)
{
    private const string Action = "funding.direct_gateway_order.bound";
    private const string Actor = "system:moon-direct-gateway";
    private const string Subject = "direct_gateway_order";

    public async Task<string> RecordAsync(DirectGatewayOrder order, CancellationToken ct = default)
    {
        if (!Valid(order)) return "invalid_gateway_order";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var reservation = await db.DirectContributionReservations.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == order.ReservationId, ct);
        if (reservation is null) return "reservation_not_found";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={reservation.ProjectId} FOR UPDATE", ct);

        var key = OrderKey(order);
        var lockKey = "moon.direct-gateway-order:" + key;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey},0))", ct);
        var subject = reservation.Id.ToString("D");
        var bindings = await db.AuditEvents.AsNoTracking().Where(row => row.Action == Action
            && (row.SubjectId == subject || row.CorrelationId == key)).Take(2).ToListAsync(ct);
        if (bindings.Count != 0)
            return bindings.Count == 1 && Decode(bindings[0], reservation) == order
                ? "already_bound" : "gateway_order_conflict";
        if (await db.DirectReservationResolutions.AsNoTracking().AnyAsync(row => row.ReservationId == reservation.Id, ct))
            return "reservation_already_resolved";

        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(Actor, Action, Subject, subject, key,
            OrganizationId: reservation.OrganizationId.ToString("D"), ProjectId: reservation.ProjectId.ToString("D"),
            AfterJson: JsonSerializer.Serialize(order)), ct);
        await transaction.CommitAsync(ct);
        return "bound";
    }

    internal static async Task<DirectGatewayOrder?> ReadAsync(MoonDbContext db,
        DirectContributionReservation reservation, CancellationToken ct)
    {
        var subject = reservation.Id.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.Action == Action && row.SubjectId == subject)
            .Take(2).ToListAsync(ct);
        return rows.Count == 1 ? Decode(rows[0], reservation) : null;
    }

    internal static bool Valid(DirectGatewayOrder order) => order.ReservationId != Guid.Empty
        && ValidReference(order.OrderReference) && ValidReference(order.MerchantReference);

    private static bool ValidReference(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && value == value.Trim();

    private static string OrderKey(DirectGatewayOrder order) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new[] { order.MerchantReference, order.OrderReference })));

    private static DirectGatewayOrder? Decode(AuditEvent row, DirectContributionReservation reservation)
    {
        if (row.ActorSubject != Actor || row.SubjectType != Subject || row.SubjectId != reservation.Id.ToString("D")
            || row.ProjectId != reservation.ProjectId.ToString("D")
            || row.OrganizationId != reservation.OrganizationId.ToString("D")) return null;

        try
        {
            var order = JsonSerializer.Deserialize<DirectGatewayOrder>(row.AfterJson ?? "null");
            return order is not null && order.ReservationId == reservation.Id && Valid(order)
                && row.CorrelationId == OrderKey(order) ? order : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
