using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectReviewBoundaryTests
{
    [Fact]
    public async Task LegacyEvaluationAndPublicationCannotInvokeServices()
    {
        var builder=WebApplication.CreateBuilder();
        builder.Services.AddScoped<IProjectService>(_=>throw new InvalidOperationException("Project service must not be invoked by retired routes."));
        builder.Services.AddScoped<MoonDbContext>(_=>throw new InvalidOperationException("Database must not be resolved by retired routes."));
        await using var app=builder.Build();
        app.MapProjectEndpoints();
        app.MapEvaluationEndpoints();
        var routes=((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().ToArray();
        var retired=routes.Where(x=>x.RoutePattern.RawText?.Contains("/evaluations",StringComparison.Ordinal)==true
            ||x.RoutePattern.RawText?.EndsWith("/publish",StringComparison.Ordinal)==true).ToArray();
        Assert.Equal(5,retired.Length);
        foreach(var endpoint in retired)
        {
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            var http=new DefaultHttpContext {RequestServices=app.Services,TraceIdentifier="fixture"};
            http.Response.Body=new MemoryStream();
            await endpoint.RequestDelegate!(http);
            Assert.Equal(409,http.Response.StatusCode);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            http.Response.Body.Position=0;
            using var body=new StreamReader(http.Response.Body);
            Assert.Contains("project_review_contract_not_ready",await body.ReadToEndAsync());
        }
        Assert.Equal(2,routes.Count(x=>x.RoutePattern.RawText?.StartsWith("/api/v1/public/projects",StringComparison.Ordinal)==true));
    }
}
