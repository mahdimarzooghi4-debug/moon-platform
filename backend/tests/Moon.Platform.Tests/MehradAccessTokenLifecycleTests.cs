using System.Net;
using System.Text;
using Moon.Platform.Api.Integrations.Mehrad;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MehradAccessTokenLifecycleTests
{
    [Fact]
    public async Task Exchange_records_receipt_time_and_respects_provider_lease()
    {
        var before = DateTimeOffset.UtcNow;
        using var http = Client(_ => Response(
            """{"access_token":"access-token","token_type":"Bearer","expires_in":43200,"scope":"openid profile","id_token":"id-token"}"""));
        var result = await new MehradSsoTokenClient(http).ExchangeCodeAsync(
            Guid.NewGuid(), "secret", "temporary-code", MehradProviderEndpoints.Staging);
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(result.ReceivedAtUtc, before, after);
        Assert.Equal(result.ReceivedAtUtc.AddHours(12), result.ExpiresAtUtc);
        result.EnsureAccessTokenUsable(after);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(43201)]
    public async Task Exchange_rejects_nonpositive_or_overlong_access_token_lifetime(int expiresIn)
    {
        using var http = Client(_ => Response(
            $$"""{"access_token":"access-token","token_type":"Bearer","expires_in":{{expiresIn}},"scope":"openid profile","id_token":"id-token"}"""));
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            new MehradSsoTokenClient(http).ExchangeCodeAsync(
                Guid.NewGuid(), "secret", "temporary-code", MehradProviderEndpoints.Staging));
        Assert.Equal(MehradFailureKind.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task Profile_request_is_rejected_locally_after_access_token_expiry()
    {
        var networkCalls = 0;
        using var http = Client(_ =>
        {
            networkCalls++;
            throw new InvalidOperationException("Expired token must not reach provider.");
        });
        var exchange = Lease() with { ReceivedAtUtc = DateTimeOffset.UtcNow.AddHours(-13) };
        await Assert.ThrowsAsync<SecurityTokenExpiredException>(() =>
            new MehradProfileClient(http).FetchProfileAsync(
                exchange, Verified(), MehradProviderEndpoints.Production));
        Assert.Equal(0, networkCalls);
    }

    [Fact]
    public async Task Introspection_typed_overload_rejects_expired_lease_before_network()
    {
        var networkCalls = 0;
        using var http = Client(_ =>
        {
            networkCalls++;
            throw new InvalidOperationException("Expired token must not reach provider.");
        });
        var exchange = Lease() with { ReceivedAtUtc = DateTimeOffset.UtcNow.AddHours(-13) };
        await Assert.ThrowsAsync<SecurityTokenExpiredException>(() =>
            new MehradIntrospectionClient(http).InspectAsync(
                exchange, Guid.NewGuid(), Guid.NewGuid(), MehradProviderEndpoints.Production));
        Assert.Equal(0, networkCalls);
    }

    [Fact]
    public async Task Profile_provider_error_uses_sanitized_error_contract()
    {
        using var http = Client(_ => Response(
            """{"success":false,"error":{"code":"PROFILE_UNAVAILABLE","message":"secret provider detail"}}""",
            HttpStatusCode.BadRequest));
        var error = await Assert.ThrowsAsync<MehradProviderFailure>(() =>
            new MehradProfileClient(http).FetchProfileAsync(
                Lease(), Verified(), MehradProviderEndpoints.Production));
        Assert.Equal(MehradFailureKind.Upstream, error.Kind);
        Assert.DoesNotContain("secret provider detail", error.ToString());
    }

    private static MehradTokenResponse Lease() =>
        new("access-token", "Bearer", 43200, "openid profile", "id-token");

    private static MehradVerifiedIdentity Verified() =>
        new(Guid.NewGuid().ToString("D"), "Synthetic", DateTimeOffset.UtcNow.AddMinutes(5));

    private static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Handler(respond));

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
