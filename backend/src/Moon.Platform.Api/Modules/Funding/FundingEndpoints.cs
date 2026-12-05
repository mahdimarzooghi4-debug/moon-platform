namespace Moon.Platform.Api.Modules.Funding;

public sealed record CreateFundingCommitmentRequest(long AmountMinor, string Currency,
    string ContributorType, Guid? ContributorOrganizationId);

public static class FundingEndpoints
{
    public static IEndpointRouteBuilder MapFundingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/projects/{projectId:guid}/commitments", (HttpContext context) => LegacyFundingBoundary.Unavailable(context))
            .RequireAuthorization();

        return endpoints;
    }

}
