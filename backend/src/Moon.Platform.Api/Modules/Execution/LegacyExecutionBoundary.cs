namespace Moon.Platform.Api.Modules.Execution;

// The historical services are retained for regression/reconciliation.
// No legacy HTTP command may mutate execution under the new five-panel contract.
// Deliberately independent of feature flags, request payloads, IDs and role elevation.
public static class LegacyExecutionBoundary
{
    public static IResult Unavailable(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new
        {
            code = "execution_contract_not_ready",
            message = "The legacy execution operation is unavailable pending the approved project execution and organization financial contracts.",
            correlation_id = context.TraceIdentifier
        }, statusCode: StatusCodes.Status409Conflict);
    }
}
