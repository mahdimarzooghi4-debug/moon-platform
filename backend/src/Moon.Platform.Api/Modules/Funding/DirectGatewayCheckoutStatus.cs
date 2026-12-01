using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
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

public sealed class RecordedCheckoutStatusAccess : IDirectCheckoutStatusAccess
{
    private const string Action = "funding.direct_checkout.owner_bound";
    private const string SubjectType = "direct_reservation";

    internal static string? ReadSubject(ClaimsPrincipal caller)
    {
        if (caller.Identity?.IsAuthenticated != true) return null;
        var subjects = caller.FindAll("sub").Take(2).ToArray();
        return subjects.Length == 1 && !string.IsNullOrWhiteSpace(subjects[0].Value)
            && subjects[0].Value.Length <= 200 ? subjects[0].Value : null;
    }

    internal static Task<Guid> BindAsync(MoonDbContext db, DirectContributionReservation reservation,
        string subject, CancellationToken ct)
    {
        var id = reservation.Id.ToString("D");
        return new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, Action, SubjectType, id, id,
            OrganizationId: reservation.OrganizationId.ToString("D"), ProjectId: reservation.ProjectId.ToString("D")), ct);
    }

    public async Task<bool> CanReadAsync(ClaimsPrincipal caller, DirectContributionReservation reservation,
        MoonDbContext db, CancellationToken ct)
    {
        var subject = ReadSubject(caller);
        if (subject is null) return false;
        var id = reservation.Id.ToString("D");
        var bindings = await db.AuditEvents.AsNoTracking().Where(row => row.Action == Action && row.SubjectId == id)
            .Take(2).ToListAsync(ct);
        if (bindings.Count != 1) return false;
        var binding = bindings[0];
        return binding.ActorSubject == subject && binding.SubjectType == SubjectType && binding.CorrelationId == id
            && binding.OrganizationId == reservation.OrganizationId.ToString("D")
            && binding.ProjectId == reservation.ProjectId.ToString("D");
    }
}
