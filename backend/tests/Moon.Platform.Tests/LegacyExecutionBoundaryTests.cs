using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class LegacyExecutionBoundaryTests
{
    [Fact]
    public async Task AllLegacyPrivateExecutionRoutesAreClosedWithoutResolvingOperationalServices()
    {
        var builder=WebApplication.CreateBuilder();
        // Register the public read service type, but never instantiate it.
        builder.Services.AddScoped<IExecutionImpactService>(_ => throw new InvalidOperationException("Public service must not be invoked by private routes."));
        await using var app=builder.Build();
        app.MapExecutionEndpoints();
        app.MapExecutionControlEndpoints();
        app.MapExecutionImpactEndpoints();
        var routes=((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().ToArray();
        var legacy=routes.Where(x=>x.RoutePattern.RawText?.StartsWith("/api/v1/projects/",StringComparison.Ordinal)==true).ToArray();
        Assert.Equal(15,legacy.Length);
        foreach(var endpoint in legacy)
        {
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            // Invoke the endpoint itself after the HTTP authorization boundary.
            // No execution service is registered; any legacy invocation fails the test.
            var context=new DefaultHttpContext {RequestServices=app.Services,TraceIdentifier="fixture"};
            context.Response.Body=new MemoryStream();
            await endpoint.RequestDelegate!(context);
            Assert.Equal(409,context.Response.StatusCode);
            Assert.Equal("no-store",context.Response.Headers.CacheControl.ToString());
            context.Response.Body.Position=0;
            using var body=new StreamReader(context.Response.Body);
            Assert.Contains("execution_contract_not_ready",await body.ReadToEndAsync());
        }
        Assert.Equal(4,routes.Count(x=>x.RoutePattern.RawText?.StartsWith("/api/v1/public/",StringComparison.Ordinal)==true));
    }
}
