namespace Moon.Platform.Api.Modules.Projects;

public static class ProjectReviewBoundary
{
    public static IResult Unavailable(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new
        {
            code = "project_review_contract_not_ready",
            message = "Legacy project evaluation and publication are unavailable pending the complete plan and authoritative organization assignment contract.",
            correlation_id = context.TraceIdentifier
        }, statusCode: StatusCodes.Status409Conflict);
    }
}
