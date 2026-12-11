using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MehradSsoHttpBoundaryTests
{
    private static readonly Guid MerchantId = Guid.Parse("6c6a2d61-63f1-44a9-9a5e-2b2d9a51f0c7");

    [Fact]
    public void Missing_merchant_configuration_fails_closed()
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["MehradSso:Enabled"] = "true" }).Build();
        Assert.False(MehradSsoRequestGuard.TryReadConfiguration(config, out _));
    }

    [Fact]
    public void Valid_configuration_requires_https_origin_without_paths_or_query()
    {
        IConfiguration Valid(string origin) => new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["MehradSso:MerchantId"] = MerchantId.ToString("D"),
                ["MehradSso:ClientSecret"] = "unit-test-secret",
                ["MehradSso:PublicOrigin"] = origin,
                ["MehradSso:Environment"] = "Staging"
            }).Build();

        Assert.True(MehradSsoRequestGuard.TryReadConfiguration(
            Valid("https://moon.example"), out var valid));
        Assert.Equal(MerchantId, valid.MerchantId);
        Assert.Equal("https://dev-api.mehrad.app/", valid.Provider.ApiOrigin.ToString());
        Assert.Equal("https://moon.example/", valid.PublicOrigin.ToString());
        Assert.False(MehradSsoRequestGuard.TryReadConfiguration(Valid("http://moon.example"), out _));
        Assert.False(MehradSsoRequestGuard.TryReadConfiguration(Valid("https://moon.example/path"), out _));
        Assert.False(MehradSsoRequestGuard.TryReadConfiguration(Valid("https://moon.example/?redirect=evil"), out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("staging")]
    [InlineData("https://attacker.example")]
    public void Unknown_or_missing_provider_environment_fails_closed(string? environment)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["MehradSso:MerchantId"] = MerchantId.ToString("D"),
                ["MehradSso:ClientSecret"] = "unit-test-secret",
                ["MehradSso:PublicOrigin"] = "https://moon.example",
                ["MehradSso:Environment"] = environment
            }).Build();
        Assert.False(MehradSsoRequestGuard.TryReadConfiguration(config, out _));
    }

    [Fact]
    public void Callback_requires_pinned_https_public_origin()
    {
        var http = Context();
        var expected = new Uri("https://moon.example");
        Assert.True(MehradSsoRequestGuard.IsExpectedHttpsOrigin(http.Request, expected));

        http.Request.Scheme = "http";
        Assert.False(MehradSsoRequestGuard.IsExpectedHttpsOrigin(http.Request, expected));
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("evil.example");
        Assert.False(MehradSsoRequestGuard.IsExpectedHttpsOrigin(http.Request, expected));
    }

    [Fact]
    public void Confirmation_requires_same_origin_and_explicit_custom_header()
    {
        var http = Context();
        var expected = new Uri("https://moon.example");
        Assert.False(MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(http.Request, expected));

        http.Request.Headers["Origin"] = "https://moon.example";
        http.Request.Headers[MehradSsoEndpoints.ConfirmationHeaderName] = "link-account";
        Assert.True(MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(http.Request, expected));

        http.Request.Headers["Origin"] = "https://evil.example";
        Assert.False(MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(http.Request, expected));

        http.Request.Headers["Origin"] = "https://moon.example";
        http.Request.Headers[MehradSsoEndpoints.ConfirmationHeaderName] = "other";
        Assert.False(MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(http.Request, expected));
    }

    [Fact]
    public void Callback_code_must_be_single_bounded_value()
    {
        var http = Context();
        http.Request.QueryString = new QueryString("?code=abc-123");
        Assert.True(MehradSsoRequestGuard.TryReadAuthorizationCode(http.Request, out var code));
        Assert.Equal("abc-123", code);

        http.Request.QueryString = new QueryString("?code=a&code=b");
        Assert.False(MehradSsoRequestGuard.TryReadAuthorizationCode(http.Request, out _));
        http.Request.QueryString = new QueryString("?code=");
        Assert.False(MehradSsoRequestGuard.TryReadAuthorizationCode(http.Request, out _));
        http.Request.QueryString = new QueryString("?code=" + new string('x', 513));
        Assert.False(MehradSsoRequestGuard.TryReadAuthorizationCode(http.Request, out _));
    }

    [Fact]
    public void Handoff_cookie_roundtrips_but_rejects_malformed_proofs()
    {
        var ticket = new MehradHandoffTicket(
            Guid.NewGuid(), new string('a', 64), DateTimeOffset.UtcNow.AddMinutes(5));
        var value = MehradSsoRequestGuard.EncodeTicket(ticket);
        Assert.True(MehradSsoRequestGuard.TryDecodeTicket(value, out var id, out var proof));
        Assert.Equal(ticket.Id, id);
        Assert.Equal(ticket.Proof, proof);
        Assert.False(MehradSsoRequestGuard.TryDecodeTicket(value + "x", out _, out _));
        Assert.False(MehradSsoRequestGuard.TryDecodeTicket("not-a-ticket", out _, out _));
        Assert.False(MehradSsoRequestGuard.TryDecodeTicket(
            ticket.Id.ToString("N") + "." + new string('g', 64), out _, out _));
    }

    [Fact]
    public void Confirmation_binds_both_displayed_identities_and_rejects_duplicate_headers()
    {
        var http = Context();
        var subject = Guid.NewGuid();
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim("sub", "moon-existing")], "test"));
        Assert.False(MehradSsoRequestGuard.TryReadConfirmedSubjects(http.Request, principal, out _));
        http.Request.Headers[MehradSsoEndpoints.ExpectedMehradSubjectHeader] = subject.ToString("D");
        http.Request.Headers[MehradSsoEndpoints.ExpectedMoonSubjectHeader] = "moon-existing";
        Assert.True(MehradSsoRequestGuard.TryReadConfirmedSubjects(http.Request, principal, out var actual));
        Assert.Equal(subject, actual);
        Assert.False(MehradSsoRequestGuard.TryReadConfirmedSubjects(http.Request, new System.Security.Claims.ClaimsPrincipal(), out _));
        http.Request.Headers[MehradSsoEndpoints.ExpectedMoonSubjectHeader] = "different";
        Assert.False(MehradSsoRequestGuard.TryReadConfirmedSubjects(http.Request, principal, out _));
        http.Request.Headers[MehradSsoEndpoints.ExpectedMoonSubjectHeader] = "moon-existing";
        http.Request.Headers[MehradSsoEndpoints.ExpectedMehradSubjectHeader] =
            new Microsoft.Extensions.Primitives.StringValues(new[] { subject.ToString("D"), subject.ToString("D") });
        Assert.False(MehradSsoRequestGuard.TryReadConfirmedSubjects(http.Request, principal, out _));
    }

    [Theory]
    [InlineData("Testing", "Staging", true, true)]
    [InlineData("Testing", "Staging", false, false)]
    [InlineData("Testing", "Production", true, false)]
    [InlineData("Production", "Staging", true, false)]
    [InlineData("Production", "Production", true, false)]
    [InlineData("Staging", "Staging", true, false)]
    [InlineData("Development", "Staging", true, false)]
    [InlineData("testing", "Staging", true, false)]
    public void Synthetic_linking_is_not_a_live_activation_switch(
        string hostEnvironment, string providerEnvironment, bool enabled, bool expected)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["MehradSso:AllowSyntheticLinking"] = enabled.ToString()
            }).Build();
        Assert.True(Moon.Platform.Api.Integrations.Mehrad.MehradProviderEndpoints.TryResolve(
            providerEnvironment, out var provider));
        Assert.Equal(expected, MehradSsoRequestGuard.CanExerciseSyntheticLinking(
            config, hostEnvironment, provider));
    }

    [Theory]
    [InlineData(true, false, false, "Staging", "https://moon.example", true)]
    [InlineData(false, false, false, "Staging", "https://moon.example", false)]
    [InlineData(true, true, false, "Staging", "https://moon.example", false)]
    [InlineData(true, false, true, "Staging", "https://moon.example", false)]
    [InlineData(true, false, false, "Production", "https://moon.example", false)]
    [InlineData(true, false, false, "Staging", "http://moon.example", false)]
    [InlineData(true, false, false, "Staging", "https://moon.example/path", false)]
    public void Callback_probe_is_staging_only_and_never_combines_with_operational_modes(
        bool probe, bool enabled, bool synthetic, string environment, string origin, bool expected)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["MehradSso:CallbackProbeOnly"] = probe.ToString(),
                ["MehradSso:Enabled"] = enabled.ToString(),
                ["MehradSso:AllowSyntheticLinking"] = synthetic.ToString(),
                ["MehradSso:Environment"] = environment,
                ["MehradSso:PublicOrigin"] = origin
            }).Build();
        Assert.Equal(expected, MehradSsoRequestGuard.TryReadProbeOrigin(config, out _));
    }

    [Theory]
    [InlineData(true, false, false, false, "Staging", true)]
    [InlineData(false, false, false, false, "Staging", false)]
    [InlineData(true, true, false, false, "Staging", false)]
    [InlineData(true, false, true, false, "Staging", false)]
    [InlineData(true, false, false, true, "Staging", false)]
    [InlineData(true, false, false, false, "Production", false)]
    public void Identity_probe_requires_separate_staging_only_mode(
        bool identity, bool transport, bool enabled, bool synthetic, string environment, bool expected)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["MehradSso:IdentityProbeOnly"] = identity.ToString(),
                ["MehradSso:CallbackProbeOnly"] = transport.ToString(),
                ["MehradSso:Enabled"] = enabled.ToString(),
                ["MehradSso:AllowSyntheticLinking"] = synthetic.ToString(),
                ["MehradSso:Environment"] = environment
            }).Build();
        Assert.Equal(expected, MehradSsoRequestGuard.CanExerciseIdentityProbe(config));
        if (identity && transport)
            Assert.False(MehradSsoRequestGuard.TryReadProbeOrigin(config, out _));
    }

    [Theory]
    [InlineData(null, "Staging", true)]
    [InlineData("IdentityProbeOnly", "Staging", false)]
    [InlineData("CallbackProbeOnly", "Staging", false)]
    [InlineData("Enabled", "Staging", false)]
    [InlineData("AllowSyntheticLinking", "Staging", false)]
    [InlineData(null, "Production", false)]
    public void Public_catalog_probe_is_separate_and_staging_only(string? conflict, string environment, bool expected)
    {
        var values = new Dictionary<string, string?>
        {
            ["MehradSso:PublicCatalogProbeOnly"] = "true",
            ["MehradSso:Environment"] = environment
        };
        if (conflict is not null) values["MehradSso:" + conflict] = "true";
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        Assert.Equal(expected, MehradSsoRequestGuard.CanExercisePublicCatalogProbe(config));
        Assert.False(MehradSsoRequestGuard.CanExerciseIdentityProbe(config));
        Assert.False(MehradSsoRequestGuard.TryReadProbeOrigin(config, out _));
    }

    private static DefaultHttpContext Context()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("moon.example");
        return ctx;
    }
}
