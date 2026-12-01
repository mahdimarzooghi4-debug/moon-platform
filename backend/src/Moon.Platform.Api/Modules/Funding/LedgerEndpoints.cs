namespace Moon.Platform.Api.Modules.Funding;

public sealed record ReverseLedgerJournalRequest(string Reason);

public static class LedgerEndpoints
{
    public static IEndpointRouteBuilder MapLedgerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/payments/{paymentId:guid}/ledger", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization(PaymentPolicies.Finance);

        endpoints.MapPost("/api/v1/ledger/journals/{journalId:guid}/reversal", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization(PaymentPolicies.Finance);

        endpoints.MapGet("/api/v1/projects/{projectId:guid}/allocable-balance", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization(PaymentPolicies.Finance);

        return endpoints;
    }

}
