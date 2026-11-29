namespace Moon.Platform.Api.Modules.Execution;

public sealed record InitializeExecutionRequest(IReadOnlyList<ExecutionStageRequest> Stages);
public sealed record ExecutionStageRequest(
    string Title,
    string Description,
    long? DisbursementLimitMinor = null,
    string? DisbursementCurrency = null);
public sealed record SubmitProgressReportRequest(string Summary);
public sealed record ReviewProgressReportRequest(string Decision, string? Note);

public static class ExecutionEndpoints
{
    public static IEndpointRouteBuilder MapExecutionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.Planner);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/reports", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/reports/{reportId:guid}/review", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.Reviewer);

        return endpoints;
    }

}
