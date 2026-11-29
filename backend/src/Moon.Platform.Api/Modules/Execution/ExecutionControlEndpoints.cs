namespace Moon.Platform.Api.Modules.Execution;

public sealed record SubmitExecutionExpenseRequest(
    long AmountMinor,
    string Currency,
    string Category,
    string Description,
    string? EvidenceReference);

public sealed record ReviewExecutionExpenseRequest(string Decision, string? Note);
public sealed record ReportExecutionRiskRequest(string Severity, string Title, string Description);
public sealed record TransitionExecutionRiskRequest(string Action, string Note);
public sealed record ExecutionFreezeRequest(string Reason);
public sealed record ReleaseExecutionDisbursementRequest(long AmountMinor, string Currency);

public static class ExecutionControlEndpoints
{
    public static IEndpointRouteBuilder MapExecutionControlEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/expenses", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/expenses/{expenseId:guid}/review", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.ExpenseReviewer);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/risks", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/risks/{riskId:guid}/transition", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.RiskManager);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/freeze", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.FreezeManager);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/unfreeze", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.FreezeManager);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/disbursements", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.Disburser);

        return endpoints;
    }

}
