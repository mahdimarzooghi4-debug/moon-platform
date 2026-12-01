namespace Moon.Platform.Api.Modules.Funding;

// Retired authenticated funding commands cannot create financial state while
// receiving-organization and direct-payment evidence contracts are incomplete.
// The existing provider callback is deliberately not intercepted here.
public static class LegacyFundingBoundary
{
    public static IResult Unavailable(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new
        {
            code = "funding_contract_not_ready",
            message = "This legacy funding operation is unavailable pending authoritative receiving-organization and payment evidence contracts.",
            correlation_id = context.TraceIdentifier
        }, statusCode: StatusCodes.Status409Conflict);
    }
}
