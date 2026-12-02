using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record DirectGatewayOrderRequest(Guid ReservationId, Guid OrganizationId, Guid AccountRef,
    Guid AccountVerificationEventId, long AmountRial, string Currency, string IdempotencyKey, string ReturnPath);
public sealed record DirectGatewayOrderResponse(string OrderReference, string MerchantReference, Uri RedirectUri);
public sealed record DirectGatewayCheckoutResult(string Code, Guid? ReservationId = null, Uri? RedirectUri = null);

public interface IDirectGatewayOrderCreator
{
    Uri PaymentOrigin { get; }

    // Repeated requests with the same idempotency key must return the same order.
    // The connector supplies the callback URL and verifies the merchant/account mapping.
    Task<DirectGatewayOrderResponse?> CreateAsync(DirectGatewayOrderRequest request, CancellationToken ct);
}

public sealed class DirectGatewayCheckout(MoonDbContext db, IContributionReservationAdmission admission,
    IDirectGatewayOrderCreator gateway)
{
    public async Task<DirectGatewayCheckoutResult> CreateAsync(ClaimsPrincipal caller,
        ReserveContributionCommand command, CancellationToken ct = default)
    {
        var result = await new DirectContributionReservationCommands(db, admission)
            .ReserveForCheckoutAsync(caller, command, ct);
        if (result.Code != "reserved" || result.ReservationId is not Guid id)
            return new(result.Code);

        var reservation = await db.DirectContributionReservations.AsNoTracking().SingleAsync(row => row.Id == id, ct);
        if (reservation.FundingClosesAtUtc <= DateTimeOffset.UtcNow
            || await db.DirectReservationResolutions.AsNoTracking().AnyAsync(row => row.ReservationId == id, ct))
            return new("checkout_closed", id);

        var response = await gateway.CreateAsync(new(id, reservation.OrganizationId, reservation.AccountRef,
            reservation.AccountVerificationEventId, reservation.AmountRial, "IRR", $"moon-reservation:{id:N}",
            $"/projects/{reservation.ProjectId:D}/payment-status/{id:D}"), ct);
        if (response is null) return new("gateway_order_pending", id);

        // Keep the accepted order available for reconciliation even if a redirect cannot be shown.
        var order = new DirectGatewayOrder(id, response.OrderReference, response.MerchantReference);
        var binding = await new DirectGatewayOrderStore(db).RecordAsync(order, ct);
        if (binding is not ("bound" or "already_bound")) return new(binding, id);
        if (reservation.FundingClosesAtUtc <= DateTimeOffset.UtcNow
            || await db.DirectReservationResolutions.AsNoTracking().AnyAsync(row => row.ReservationId == id, ct))
            return new("checkout_closed", id);
        if (!IsPaymentRedirect(response.RedirectUri, gateway.PaymentOrigin))
            return new("invalid_gateway_redirect", id);
        return new("checkout_ready", id, response.RedirectUri);
    }

    internal static bool IsPaymentRedirect(Uri redirect, Uri origin) =>
        redirect.IsAbsoluteUri && origin.IsAbsoluteUri
        && redirect.Scheme == Uri.UriSchemeHttps && origin.Scheme == Uri.UriSchemeHttps
        && redirect.UserInfo.Length == 0 && origin.UserInfo.Length == 0
        && Uri.Compare(redirect, origin, UriComponents.SchemeAndServer,
            UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;
}
