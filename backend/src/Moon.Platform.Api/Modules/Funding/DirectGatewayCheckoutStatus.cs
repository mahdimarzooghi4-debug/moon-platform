using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Funding;

// Resolves the authenticated participant against the stored reservation identity.
// The reservation ID and provider callback parameters are not proofs of ownership.
public interface IDirectCheckoutStatusAccess
{
    Task<bool> CanReadAsync(ClaimsPrincipal caller, DirectContributionReservation reservation,
        MoonDbContext db, CancellationToken ct);
}

public sealed record DirectGatewayCheckoutStatus(string Code, Guid? ReceiptId = null);

public static class DirectGatewayCheckoutStatusEndpoint
{
    public static async Task<IResult> ReadAsync(Guid projectId, Guid reservationId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (caller.Identity?.IsAuthenticated != true) return Results.Unauthorized();
        if (projectId == Guid.Empty || reservationId == Guid.Empty) return Results.NotFound();
        var access = context.RequestServices?.GetServices<IDirectCheckoutStatusAccess>().Take(2).ToArray();
        if (access is not { Length: 1 })
            return Results.Json(new DirectGatewayCheckoutStatus("checkout_status_unavailable"), statusCode: 503);

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var reservation = await db.DirectContributionReservations.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == reservationId && row.ProjectId == projectId, ct);
        if (reservation is null || !await access[0].CanReadAsync(caller, reservation, db, ct))
            return Results.NotFound();

        var resolution = await db.DirectReservationResolutions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.ReservationId == reservationId, ct);
        if (resolution is null) return Results.Ok(new DirectGatewayCheckoutStatus("payment_pending"));
        if (resolution.ReceiptId is not Guid receiptId)
            return Results.Ok(new DirectGatewayCheckoutStatus("no_payment_recorded"));

        var reconciled = await db.DirectFundingReceipts.AsNoTracking().AnyAsync(row => row.Id == receiptId
            && row.ProjectId == projectId && row.ProjectVersionId == reservation.ProjectVersionId
            && row.AssociationId == reservation.AssociationId && row.OrganizationId == reservation.OrganizationId
            && row.AccountRef == reservation.AccountRef && row.AccountVerificationEventId == reservation.AccountVerificationEventId
            && row.ContributorRef == reservation.ContributorRef && row.ContributorKind == reservation.ContributorKind
            && row.AmountRial == reservation.AmountRial, ct);
        return Results.Ok(reconciled
            ? new DirectGatewayCheckoutStatus("receipt_recorded", receiptId)
            : new DirectGatewayCheckoutStatus("payment_pending"));
    }
}
