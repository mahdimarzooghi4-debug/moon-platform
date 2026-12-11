using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Moon.Platform.Api.Integrations.Mehrad;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MehradProviderStatusTests
{
    private static readonly Guid Merchant = Guid.NewGuid();
    private static readonly Guid Subject = Guid.NewGuid();

    [Theory]
    [InlineData(400, "SSO_INVALID_GRANT", MehradFailureKind.InvalidGrant)]
    [InlineData(401, "SSO_UNAUTHORIZED_CLIENT", MehradFailureKind.UnauthorizedClient)]
    [InlineData(422, "VALIDATION_ERROR", MehradFailureKind.Validation)]
    [InlineData(400, "SSO_UNSUPPORTED_GRANT_TYPE", MehradFailureKind.UnsupportedGrant)]
    [InlineData(400, "SSO_INVALID_REQUEST", MehradFailureKind.InvalidRequest)]
    [InlineData(500, "SSO_INVALID_GRANT", MehradFailureKind.Upstream)]
    [InlineData(400, "UNKNOWN", MehradFailureKind.Upstream)]
    public async Task Token_exchange_classifies_only_documented_status_and_code_pairs(
        int status, string code, MehradFailureKind expected)
    {
        var calls = 0;
        using var http = Client(_ =>
        {
            calls++;
            return Response(JsonSerializer.Serialize(new
            {
                success = false, error = new { code, message = "private-upstream-value" }
            }), (HttpStatusCode)status);
        });
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            new MehradSsoTokenClient(http).ExchangeCodeAsync(Merchant, "test-secret",
                "test-code", MehradProviderEndpoints.Staging));
        Assert.Equal(expected, error.Kind);
        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.DoesNotContain("private-upstream-value", error.ToString());
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"success\":true,\"error\":{\"code\":\"SSO_INVALID_GRANT\"}}")]
    public async Task Unknown_error_body_is_sanitized(string body)
    {
        using var response = Response(body, HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            MehradProviderFailure.EnsureSuccessAsync(response));
        Assert.Equal(MehradFailureKind.Upstream, error.Kind);
    }

    [Fact]
    public async Task Oversized_error_body_is_not_trusted()
    {
        using var response = Response(new string(' ', 8193) +
            "{\"success\":false,\"error\":{\"code\":\"SSO_INVALID_GRANT\"}}",
            HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            MehradProviderFailure.EnsureSuccessAsync(response));
        Assert.Equal(MehradFailureKind.Upstream, error.Kind);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    public async Task Invalid_success_body_is_provider_failure(string body)
    {
        using var http = Client(_ => Response(body));
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            new MehradSsoTokenClient(http).ExchangeCodeAsync(Merchant, "secret", "code",
                MehradProviderEndpoints.Staging));
        Assert.Equal(MehradFailureKind.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task Active_status_is_exactly_bound_to_merchant_subject_and_environment()
    {
        var service = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://dev-api.mehrad.app/gateway/sso/introspect", request.RequestUri!.ToString());
            Assert.Null(request.Headers.Authorization);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("fixture-access", json.RootElement.GetProperty("token").GetString());
            Assert.Equal(Merchant, json.RootElement.GetProperty("merchant_id").GetGuid());
            Assert.Equal(2, json.RootElement.EnumerateObject().Count());
            return Response(JsonSerializer.Serialize(new { active = true, merchant_id = Merchant,
                sub = Subject, service_id = service, scope = "openid profile", iat = now - 60, exp = now + 60 }));
        }));
        var result = await new MehradIntrospectionClient(http).InspectAsync(
            "fixture-access", Merchant, Subject, MehradProviderEndpoints.Staging);
        Assert.NotNull(result);
        Assert.Equal(service, result!.ServiceId);
        Assert.Equal(Subject, result.Subject);
        Assert.Equal(new[] { "openid", "profile" }, result.Scopes);
    }

    [Fact]
    public async Task Inactive_token_is_not_usable()
    {
        using var http = Client(_ => Response("{\"active\":false}"));
        Assert.Null(await new MehradIntrospectionClient(http).InspectAsync(
            "fixture-access", Merchant, Subject, MehradProviderEndpoints.Production));
    }

    [Theory]
    [InlineData("merchant")]
    [InlineData("subject")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("scope")]
    [InlineData("service")]
    [InlineData("missing-active")]
    public async Task Invalid_active_status_fails_closed(string defect)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new Dictionary<string, object?>
        {
            ["active"] = true, ["merchant_id"] = defect == "merchant" ? Guid.NewGuid() : Merchant,
            ["sub"] = defect == "subject" ? Guid.NewGuid() : Subject,
            ["service_id"] = defect == "service" ? Guid.Empty : Guid.NewGuid(),
            ["scope"] = defect == "scope" ? "" : "openid",
            ["iat"] = defect == "future" ? now + 30 : now - 60,
            ["exp"] = defect == "expired" ? now - 1 : now + 60
        };
        if (defect == "missing-active") payload.Remove("active");
        using var http = Client(_ => Response(JsonSerializer.Serialize(payload)));
        await Assert.ThrowsAnyAsync<SecurityTokenException>(() =>
            new MehradIntrospectionClient(http).InspectAsync("fixture-access", Merchant,
                Subject, MehradProviderEndpoints.Production));
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("inactive", false)]
    [InlineData("scope", false)]
    [InlineData("merchant", false)]
    [InlineData("subject", false)]
    [InlineData("expired", false)]
    public async Task Public_catalog_checks_active_status_without_issuing_identity(string defect, bool expected)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var exchange = new MehradTokenResponse("fixture-access", "Bearer", 300, "profile", null);
        using var http = Client(_ => Response(JsonSerializer.Serialize(new
        {
            active = defect != "inactive", merchant_id = defect == "merchant" ? Guid.NewGuid() : Merchant,
            sub = defect == "subject" ? Guid.Empty : Subject, service_id = Guid.NewGuid(),
            scope = defect == "scope" ? "balance" : "profile", iat = now - 60,
            exp = defect == "expired" ? now - 1 : now + 60
        })));
        var client = new MehradIntrospectionClient(http);
        if (defect is "merchant" or "subject" or "expired")
            await Assert.ThrowsAnyAsync<SecurityTokenException>(() =>
                client.IsActiveForPublicCatalogAsync(exchange, Merchant, MehradProviderEndpoints.Staging));
        else
            Assert.Equal(expected, await client.IsActiveForPublicCatalogAsync(exchange, Merchant, MehradProviderEndpoints.Staging));
    }

    private static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Handler(request => Task.FromResult(respond(request))));

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => respond(request);
    }
}
