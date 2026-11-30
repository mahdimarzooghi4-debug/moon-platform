using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.Execution;

namespace Moon.Platform.Api.Modules.Funding;

// Recorded database capacity is informational, not confirmation of complete
// external bank history, a valid payment gateway or an approved deadline.
public sealed record PublicContributionOptions(Guid ProjectId,string Status,string MinimumRial,string IncrementRial,
    string? TargetRial,string? RecordedRemainingRial,bool CanInitiate);

public sealed record BeginContributionCheckout(Guid CommandId, string AmountRial);

public static class PublicContributionEndpoints
{
    public static void MapPublicContributionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/contribution-options", ReadAsync).AllowAnonymous();
        endpoints.MapPost("/api/v1/public/projects/{projectId:guid}/contribution-checkout", BeginAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/contribution-checkout/{reservationId:guid}",
            DirectGatewayCheckoutStatusEndpoint.ReadAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/public/projects/{projectId:guid}/residual-choice/view", ResidualChoiceEndpoint.ViewAsync)
            .RequireAuthorization();
        endpoints.MapPost("/api/v1/public/projects/{projectId:guid}/residual-choice", ResidualChoiceEndpoint.RecordAsync)
            .RequireAuthorization();
    }

    public static async Task<IResult> BeginAsync(Guid projectId, BeginContributionCheckout input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (caller.Identity?.IsAuthenticated != true) return Results.Unauthorized();
        if (projectId == Guid.Empty || input.CommandId == Guid.Empty
            || !long.TryParse(input.AmountRial, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount < FundingCapacityBoundary.MinimumContributionRial
            || amount % FundingCapacityBoundary.ContributionIncrementRial != 0)
            return Results.BadRequest(new DirectGatewayCheckoutResult("invalid_contribution_amount_or_command"));

        if (CheckoutSources(context) is not { } sources)
            return Results.Json(new DirectGatewayCheckoutResult("payment_source_unavailable"), statusCode: 503);

        ReserveContributionCommand command;
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct))
        {
            var snapshot = await DirectFundingClosure.ReadSnapshotAsync(db, projectId, ct);
            if (snapshot is null)
                return Results.Conflict(new DirectGatewayCheckoutResult("financial_history_unverified"));
            var rows = await db.OfficialAccountEvents.AsNoTracking().Where(e => e.OrganizationId == snapshot.OrganizationId)
                .OrderBy(e => e.Revision).ToListAsync(ct);
            RecordedOfficialAccount account;
            try { account = OfficialAccountHistory.Replay(snapshot.OrganizationId, rows); }
            catch (Exception error) when (error is InvalidOperationException or OverflowException)
            {
                return Results.Conflict(new DirectGatewayCheckoutResult("official_account_unverified"));
            }
            if (account.VerificationEventId is not Guid verificationId)
                return Results.Conflict(new DirectGatewayCheckoutResult("official_account_unverified"));
            command = new(input.CommandId, projectId, snapshot.VersionId, snapshot.AssociationId, verificationId, amount);
        }

        var result = await new DirectGatewayCheckout(db, sources.Admission, sources.Gateway).CreateAsync(caller, command, ct);
        return result.Code switch
        {
            "checkout_ready" => Results.Ok(result),
            "gateway_order_pending" => Results.Json(result, statusCode: 202),
            "invalid_gateway_redirect" => Results.Json(result, statusCode: 502),
            _ => Results.Conflict(result)
        };
    }

    private static (IContributionReservationAdmission Admission, IDirectGatewayOrderCreator Gateway)? CheckoutSources(HttpContext context)
    {
        var admissions = context.RequestServices?.GetServices<IContributionReservationAdmission>().Take(2).ToArray();
        var gateways = context.RequestServices?.GetServices<IDirectGatewayOrderCreator>().Take(2).ToArray();
        return admissions is { Length: 1 } && gateways is { Length: 1 } ? (admissions[0], gateways[0]) : null;
    }

    private static string Money(long value)=>value.ToString(CultureInfo.InvariantCulture);

    public static async Task<IResult> ReadAsync(Guid projectId,HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var card=(await PublicProjectCatalog.ListAsync(db,projectId,ct)).SingleOrDefault();
        if(card is null)return Results.NotFound();
        PublicContributionOptions View(string state,long? remaining=null,bool canInitiate=false)=>new(projectId,state,
            Money(FundingCapacityBoundary.MinimumContributionRial),Money(FundingCapacityBoundary.ContributionIncrementRial),
            card.FundingCurrency=="IRR"?card.TargetMinor:null,remaining is long n?Money(n):null,canInitiate);
        if(card.IsClosed)return Results.Ok(View("funding_closed"));
        var snapshot=await DirectFundingClosure.ReadSnapshotAsync(db,projectId,ct);
        if(snapshot is null)return Results.Ok(View("financial_history_unverified"));
        var key=projectId.ToString();
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="project"&&x.SubjectId==key
            &&(x.Action==DirectFundingClosure.Action||x.Action=="execution.start.authorized"),ct))
            return Results.Ok(View("funding_closed"));
        var now=DateTimeOffset.UtcNow;
        if((snapshot.ReservedWindowEndUtc is DateTimeOffset cutoff&&now>=cutoff)
            ||now>=FundingCalendar.ClosesAtUtc(snapshot.PublishedAtUtc))
            return Results.Ok(View("funding_closed"));
        var pending=await db.DirectContributionReservations.AsNoTracking().Where(x=>x.ProjectId==projectId
            &&!db.DirectReservationResolutions.Any(y=>y.ReservationId==x.Id)).SumAsync(x=>(decimal)x.AmountRial,ct);
        pending+=snapshot.PendingResidualRial;
        if(pending<0||pending>long.MaxValue||pending!=decimal.Truncate(pending))return Results.Ok(View("financial_history_unverified"));
        if(snapshot.ReceivedRial>snapshot.TargetRial)return Results.Ok(View("observed_excess_requires_review",0));
        var remaining=Math.Max(0m,(decimal)snapshot.TargetRial-snapshot.ReceivedRial-pending);
        var accountRows=await db.OfficialAccountEvents.AsNoTracking().Where(x=>x.OrganizationId==snapshot.OrganizationId)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        RecordedOfficialAccount account;
        try{account=OfficialAccountHistory.Replay(snapshot.OrganizationId,accountRows);}
        catch(InvalidOperationException){return Results.Ok(View("financial_history_unverified"));}
        catch(OverflowException){return Results.Ok(View("financial_history_unverified"));}
        if(!account.HasRecordedVerification||!await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==snapshot.OrganizationId
            &&x.Status=="active"&&(x.Type=="supervisor"||x.Type=="emdad"),ct))
            return Results.Ok(View("official_account_unverified"));
        if (remaining < FundingCapacityBoundary.MinimumContributionRial)
            return Results.Ok(View("recorded_capacity_insufficient", (long)remaining));
        var canInitiate = CheckoutSources(context) is not null;
        return Results.Ok(View(canInitiate ? "checkout_available" : "payment_source_unavailable",
            (long)remaining, canInitiate));
    }
}
