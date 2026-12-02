namespace Moon.Platform.Api.Modules.Execution;

public sealed record SubmitImpactMetricRequest(
    string Key,
    string Label,
    string Unit,
    string Aggregation,
    decimal? TargetValue,
    decimal ActualValue);

public sealed record SubmitImpactReportRequest(
    string Title,
    string Summary,
    string Methodology,
    string? Geography,
    IReadOnlyList<SubmitImpactMetricRequest> Metrics);

public sealed record ReviewImpactReportRequest(string Decision, string? Note);
public sealed record CloseoutExecutionRequest(string Note);

public static class ExecutionImpactEndpoints
{
    public static IEndpointRouteBuilder MapExecutionImpactEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/projects/{projectId:guid}/execution/impact-reports", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/impact-reports", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization();

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/impact-reports/{impactReportId:guid}/review", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.ImpactReviewer);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/stages/{stageId:guid}/impact-reports/{impactReportId:guid}/publish", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.ImpactPublisher);

        endpoints.MapPost("/api/v1/projects/{projectId:guid}/execution/closeout", (HttpContext context) => LegacyExecutionBoundary.Unavailable(context))
            .RequireAuthorization(ExecutionPolicies.CloseoutManager);

        endpoints.MapGet("/api/v1/public/impact-reports", async Task<IResult> (
            IExecutionImpactService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetPublicReportsAsync(cancellationToken)));

        endpoints.MapGet("/api/v1/public/impact-reports/{impactReportId:guid}", async Task<IResult> (
            Guid impactReportId,
            IExecutionImpactService service,
            CancellationToken cancellationToken) =>
        {
            var report = await service.GetPublicReportAsync(impactReportId, cancellationToken);
            return report is null ? Results.NotFound() : Results.Ok(report);
        });

        endpoints.MapGet("/api/v1/public/impact-overview", async Task<IResult> (
            IExecutionImpactService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetPublicOverviewAsync(cancellationToken)));

        endpoints.MapGet("/api/v1/public/landing-kpis", async Task<IResult> (
            IExecutionImpactService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetPublicLandingKpisAsync(cancellationToken)));

        return endpoints;
    }

}
