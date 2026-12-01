using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class LegacyFundingBoundaryTests
{
    [Fact]
    public async Task AuthenticatedLegacyFundingRoutesCannotInvokeFinancialServices()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped<IPaymentService>(_ => throw new InvalidOperationException("Financial service must not be invoked by retired routes."));
        await using var app = builder.Build();
        app.MapFundingEndpoints();
        app.MapPaymentEndpoints();
        app.MapLedgerEndpoints();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(x => x.Endpoints).OfType<RouteEndpoint>().ToArray();
        Assert.Equal(8, routes.Length);
        var callback = Assert.Single(routes, x => x.RoutePattern.RawText == "/api/v1/payments/webhook");
        Assert.NotNull(callback.Metadata.GetMetadata<IAllowAnonymous>());
        var retired = routes.Where(x => x != callback).ToArray();
        Assert.Equal(7, retired.Length);
        foreach (var endpoint in retired)
        {
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            var http = new DefaultHttpContext { RequestServices = app.Services, TraceIdentifier = "fixture" };
            http.Response.Body = new MemoryStream();
            await endpoint.RequestDelegate!(http);
            Assert.Equal(409, http.Response.StatusCode);
            Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
            http.Response.Body.Position = 0;
            using var body = new StreamReader(http.Response.Body);
            Assert.Contains("funding_contract_not_ready", await body.ReadToEndAsync());
        }
    }
}
