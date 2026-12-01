using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Evaluations;

public static class EvaluationPolicies
{
    public const string Evaluator = "phase1-evaluator";
    public const string DecisionMaker = "phase1-decision-maker";
}

public sealed record AssignEvaluationRequest(string EvaluatorSubject);
public sealed record ConflictDeclarationRequest(bool HasConflict, string? Reason);
public sealed record CompleteEvaluationRequest(string Recommendation, string Rationale);
public sealed record RecordDecisionRequest(string Outcome, string Reason);

public static class EvaluationEndpoints
{
    public static IEndpointRouteBuilder MapEvaluationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/projects/{projectId:guid}/evaluations", (HttpContext context) => ProjectReviewBoundary.Unavailable(context))
            .RequireAuthorization(EvaluationPolicies.DecisionMaker);

        endpoints.MapPost("/api/v1/evaluations/{evaluationId:guid}/conflict", (HttpContext context) => ProjectReviewBoundary.Unavailable(context))
            .RequireAuthorization(EvaluationPolicies.Evaluator);

        endpoints.MapPost("/api/v1/evaluations/{evaluationId:guid}/complete", (HttpContext context) => ProjectReviewBoundary.Unavailable(context))
            .RequireAuthorization(EvaluationPolicies.Evaluator);

        endpoints.MapPost("/api/v1/evaluations/{evaluationId:guid}/decision", (HttpContext context) => ProjectReviewBoundary.Unavailable(context))
            .RequireAuthorization(EvaluationPolicies.DecisionMaker);

        return endpoints;
    }

}
