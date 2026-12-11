using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Moon.Platform.Api.Common;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Mehrad;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

/// <summary>
/// Real HTTP routing, bearer middleware, provider JWT validation and PostgreSQL.
/// Provider HTTP and the Moon token issuer are local synthetic fixtures; this
/// is not a real Mehrad/Keycloak environment or seamless SSO test.
/// </summary>
public sealed class MehradLinkHttpFlowTests : IAsyncLifetime
{
    private readonly string _connectionString = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only";
    private readonly Guid _merchant = Guid.NewGuid();
    private readonly Guid _providerSubject = Guid.NewGuid();
    private const string MoonSubject = "isolated-existing-moon-user";
    private const string Origin = "https://moon.example";
    private const string Prefix = "/api/v1/integrations/mehrad/sso";

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        db.Users.Add(new AppUser { ExternalSubject = MoonSubject, DisplayName = "Synthetic account" });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDb();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task Existing_account_link_requires_real_bearer_and_explicit_confirmation_and_rejects_replay()
    {
        using var providerRsa = RSA.Create(2048);
        var moonKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        const string moonIssuer = "https://synthetic-issuer.invalid";
        const string moonAudience = "moon-api";
        var token = SignToken(new SigningCredentials(moonKey, SecurityAlgorithms.HmacSha256),
            moonIssuer, moonAudience, MoonSubject);
        var providerToken = SignToken(new SigningCredentials(
            new RsaSecurityKey(providerRsa) { KeyId = "fixture-rsa" }, SecurityAlgorithms.RsaSha256),
            MehradProviderEndpoints.Staging.ExpectedIssuer, _merchant.ToString("D"),
            _providerSubject.ToString("D"), new Claim("token_type", "sso_id"));
        var publicKey = providerRsa.ExportParameters(false);
        var jwks = JsonSerializer.Serialize(new
        {
            keys = new[] { new { kty = "RSA", kid = "fixture-rsa", use = "sig", alg = "RS256",
                n = Base64UrlEncoder.Encode(publicKey.Modulus!),
                e = Base64UrlEncoder.Encode(publicKey.Exponent!) } }
        });
        var exchangeCalls = 0;
        var jwksCalls = 0;
        var expectedCode = "fixture-code";
        string? tokenForExchange = providerToken;
        var scopeForExchange = "openid profile";
        var introspectionCalls = 0;
        var introspectionActive = true;
        var profileCalls = 0;
        var profileSubject = _providerSubject;
        string? profileMobile = "09123456789";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            EnvironmentName = "Testing"
        });
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MehradSso:Enabled"] = "true",
            ["MehradSso:Environment"] = "Staging",
            ["MehradSso:MerchantId"] = _merchant.ToString("D"),
            ["MehradSso:ClientSecret"] = "synthetic-only-secret",
            ["MehradSso:PublicOrigin"] = Origin
        });
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddDbContext<MoonDbContext>(o => o.UseNpgsql(_connectionString));
        builder.Services.AddScoped<IAuditWriter, AuditWriter>();
        builder.Services.AddScoped<MehradAccountLinkService>();
        builder.Services.AddScoped<MehradSsoHandoffService>();
        builder.Services.AddHttpClient<MehradSsoTokenClient>().ConfigurePrimaryHttpMessageHandler(
            () => new FixtureHandler(async request =>
            {
                Interlocked.Increment(ref exchangeCalls);
                Assert.Equal(MehradProviderEndpoints.Staging.TokenUrl, request.RequestUri);
                Assert.Equal(HttpMethod.Post, request.Method);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                var root = body.RootElement;
                Assert.Equal(_merchant.ToString("D"), root.GetProperty("merchant_id").GetString());
                Assert.Equal(expectedCode, root.GetProperty("code").GetString());
                Assert.Equal(MehradSsoTokenClient.CreateClientSignature("synthetic-only-secret", expectedCode),
                    root.GetProperty("client_signature").GetString());
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    access_token = "synthetic-provider-access",
                    token_type = "Bearer", expires_in = 300,
                    scope = scopeForExchange, id_token = tokenForExchange
                }));
            }));
        builder.Services.AddHttpClient<MehradIdTokenValidator>().ConfigurePrimaryHttpMessageHandler(
            () => new FixtureHandler(request =>
            {
                Interlocked.Increment(ref jwksCalls);
                Assert.Equal(MehradProviderEndpoints.Staging.JwksUrl, request.RequestUri);
                return Task.FromResult(JsonResponse(jwks));
            }));
        builder.Services.AddHttpClient<MehradIntrospectionClient>().ConfigurePrimaryHttpMessageHandler(
            () => new FixtureHandler(async request =>
            {
                Interlocked.Increment(ref introspectionCalls);
                Assert.Equal(MehradProviderEndpoints.Staging.IntrospectionUrl, request.RequestUri);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal("synthetic-provider-access", body.RootElement.GetProperty("token").GetString());
                Assert.Equal(_merchant, body.RootElement.GetProperty("merchant_id").GetGuid());
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    active = introspectionActive, merchant_id = _merchant, sub = _providerSubject,
                    service_id = Guid.NewGuid(), scope = "profile", iat = now - 1, exp = now + 60
                }));
            }));
        builder.Services.AddHttpClient<MehradProfileClient>().ConfigurePrimaryHttpMessageHandler(
            () => new FixtureHandler(request =>
            {
                Interlocked.Increment(ref profileCalls);
                Assert.Equal(MehradProviderEndpoints.Staging.ProfileUrl, request.RequestUri);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal("synthetic-provider-access", request.Headers.Authorization?.Parameter);
                return Task.FromResult(JsonResponse(JsonSerializer.Serialize(new
                {
                    sub = profileSubject, mobile = profileMobile, national_code = "ignored-fixture"
                })));
            }));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = moonIssuer,
                ValidateAudience = true, ValidAudience = moonAudience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = moonKey,
                ValidateLifetime = true, RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
            };
        });
        builder.Services.AddAuthorization();

        await using var app = builder.Build();
        app.UseTrustedProxyHttps("127.0.0.1");
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapMehradSsoEndpoints();
        await app.StartAsync();

        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false
        }) { BaseAddress = new Uri(app.Urls.Single()) };

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string route,
            string? bearer = null, string? cookie = null, string? origin = null,
            string? subject = null, bool https = true, string action = "link-account")
        {
            using var request = new HttpRequestMessage(method, Prefix + route);
            request.Headers.Host = "moon.example";
            if (https) request.Headers.Add("X-Forwarded-Proto", "https");
            if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
            if (origin is not null) request.Headers.Add("Origin", origin);
            if (subject is not null)
            {
                request.Headers.Add(MehradSsoEndpoints.ConfirmationHeaderName, action);
                request.Headers.Add(MehradSsoEndpoints.ExpectedMoonSubjectHeader, MoonSubject);
                request.Headers.Add(MehradSsoEndpoints.ExpectedMehradSubjectHeader, subject);
            }
            return await client.SendAsync(request);
        }

        app.Configuration["MehradSso:Enabled"] = "false";
        using (var disabled = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code"))
            Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        app.Configuration["MehradSso:CallbackProbeOnly"] = "true";
        app.Configuration["MehradSso:ClientSecret"] = "";
        app.Configuration["MehradSso:MerchantId"] = "";
        using (var probe = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code"))
        {
            Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
            Assert.True(probe.Headers.CacheControl?.NoStore == true);
            Assert.False(probe.Headers.Contains("Set-Cookie"));
            var message = await probe.Content.ReadAsStringAsync();
            Assert.Contains("مسیر انتقال به سامانه ماه برقرار است", message);
            Assert.DoesNotContain("fixture-code", message);
        }
        using (var missing = await SendAsync(HttpMethod.Get, "/callback"))
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using (var badProbe = await SendAsync(HttpMethod.Get, "/callback?code=a&code=b"))
            Assert.Equal(HttpStatusCode.BadRequest, badProbe.StatusCode);
        using (var httpProbe = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code", https: false))
            Assert.Equal(HttpStatusCode.Forbidden, httpProbe.StatusCode);
        using (var previewOff = await SendAsync(HttpMethod.Get, "/handoff-preview", token))
            Assert.Equal(HttpStatusCode.NotFound, previewOff.StatusCode);
        app.Configuration["MehradSso:Enabled"] = "true";
        using (var unsafeMode = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unsafeMode.StatusCode);
        using (var linkOff = await SendAsync(HttpMethod.Post, "/link-existing", token))
            Assert.Equal(HttpStatusCode.NotFound, linkOff.StatusCode);
        using (var continueOff = await SendAsync(HttpMethod.Post, "/continue-linked", token))
            Assert.Equal(HttpStatusCode.NotFound, continueOff.StatusCode);
        Assert.Equal(0, exchangeCalls);
        Assert.Equal(0, jwksCalls);
        await using (var probeDb = CreateDb())
        {
            Assert.Empty(await probeDb.MehradSsoHandoffs.ToListAsync());
            Assert.Empty(await probeDb.MehradIdentityLinks.ToListAsync());
        }
        app.Configuration["MehradSso:CallbackProbeOnly"] = "false";
        app.Configuration["MehradSso:ClientSecret"] = "synthetic-only-secret";
        app.Configuration["MehradSso:MerchantId"] = _merchant.ToString("D");

        using (var insecure = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code", https: false))
            Assert.Equal(HttpStatusCode.Forbidden, insecure.StatusCode);
        using (var duplicate = await SendAsync(HttpMethod.Get, "/callback?code=a&code=b"))
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(0, exchangeCalls);
        Assert.Equal(0, jwksCalls);

        using var callback = await SendAsync(HttpMethod.Get, "/callback?code=fixture-code");
        Assert.Equal(HttpStatusCode.SeeOther, callback.StatusCode);
        Assert.Equal("/mehrad/confirm", callback.Headers.Location?.OriginalString);
        Assert.True(callback.Headers.CacheControl?.NoStore == true);
        Assert.Equal("no-referrer", Assert.Single(callback.Headers.GetValues("Referrer-Policy")));
        var setCookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"));
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookie = setCookie.Split(';')[0];
        Assert.StartsWith(MehradSsoEndpoints.HandoffCookieName + "=", cookie);
        Assert.Equal(1, exchangeCalls);
        Assert.Equal(1, jwksCalls);

        using (var anonymous = await SendAsync(HttpMethod.Get, "/handoff-preview", cookie: cookie))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var wrongIssuer = await SendAsync(HttpMethod.Get, "/handoff-preview",
            bearer: providerToken, cookie: cookie))
            Assert.Equal(HttpStatusCode.Unauthorized, wrongIssuer.StatusCode);
        using (var anonymousLink = await SendAsync(HttpMethod.Post, "/link-existing",
            cookie: cookie, origin: Origin, subject: _providerSubject.ToString("D")))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousLink.StatusCode);

        using (var blockedPreview = await SendAsync(HttpMethod.Get, "/handoff-preview", token, cookie))
        {
            Assert.Equal(HttpStatusCode.OK, blockedPreview.StatusCode);
            using var body = JsonDocument.Parse(await blockedPreview.Content.ReadAsStringAsync());
            Assert.Equal("linking_blocked", body.RootElement.GetProperty("linkState").GetString());
        }
        using (var blockedLink = await SendAsync(HttpMethod.Post, "/link-existing",
            token, cookie, Origin, _providerSubject.ToString("D")))
        {
            Assert.Equal(HttpStatusCode.Conflict, blockedLink.StatusCode);
            using var body = JsonDocument.Parse(await blockedLink.Content.ReadAsStringAsync());
            Assert.Equal("mehrad_linking_blocked", body.RootElement.GetProperty("code").GetString());
        }
        await using (var blockedDb = CreateDb())
        {
            Assert.Empty(await blockedDb.MehradIdentityLinks.ToListAsync());
            Assert.Null((await blockedDb.MehradSsoHandoffs.SingleAsync()).ConsumedAtUtc);
        }
        // Positive linking is exercised only against the synthetic provider in Testing.
        app.Configuration["MehradSso:AllowSyntheticLinking"] = "true";

        using (var preview = await SendAsync(HttpMethod.Get, "/handoff-preview", token, cookie))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            using var body = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
            Assert.Equal(_providerSubject.ToString("D"), body.RootElement.GetProperty("mehradSubject").GetString());
            Assert.Equal("unlinked", body.RootElement.GetProperty("linkState").GetString());
            Assert.False(body.RootElement.TryGetProperty("proof", out _));
            Assert.False(body.RootElement.TryGetProperty("id_token", out _));
        }
        using (var foreignOrigin = await SendAsync(HttpMethod.Post, "/link-existing",
            token, cookie, "https://other.invalid", _providerSubject.ToString("D")))
            Assert.Equal(HttpStatusCode.Forbidden, foreignOrigin.StatusCode);
        using (var changed = await SendAsync(HttpMethod.Post, "/link-existing",
            token, cookie, Origin, Guid.NewGuid().ToString("D")))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        using (var noLink = await SendAsync(HttpMethod.Post, "/continue-linked",
            token, cookie, Origin, _providerSubject.ToString("D"), action: "continue-linked"))
            Assert.Equal(HttpStatusCode.Conflict, noLink.StatusCode);

        await using (var before = CreateDb())
        {
            Assert.Empty(await before.MehradIdentityLinks.ToListAsync());
            Assert.Null((await before.MehradSsoHandoffs.SingleAsync()).ConsumedAtUtc);
        }
        using (var link = await SendAsync(HttpMethod.Post, "/link-existing",
            token, cookie, Origin, _providerSubject.ToString("D")))
        {
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);
            using var body = JsonDocument.Parse(await link.Content.ReadAsStringAsync());
            Assert.True(body.RootElement.GetProperty("linked").GetBoolean());
            Assert.Single(link.Headers.GetValues("Set-Cookie"));
        }
        using (var replay = await SendAsync(HttpMethod.Post, "/link-existing",
            token, cookie, Origin, _providerSubject.ToString("D")))
            Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        using (var consumed = await SendAsync(HttpMethod.Get, "/handoff-preview", token, cookie))
            Assert.Equal(HttpStatusCode.Gone, consumed.StatusCode);

        app.Configuration["MehradSso:AllowSyntheticLinking"] = "false";
        // Fresh synthetic handoff for a returning, already linked account.
        // No real provider call or new Keycloak session is represented by this fixture.
        MehradHandoffTicket returningTicket;
        await using (var returningDb = CreateDb())
        {
            returningTicket = await new MehradSsoHandoffService(returningDb).IssueAsync(
                new MehradVerifiedIdentity(_providerSubject.ToString("D"), null,
                    DateTimeOffset.UtcNow.AddMinutes(5)), _merchant);
        }
        var returningCookie = MehradSsoEndpoints.HandoffCookieName + "=" +
            MehradSsoRequestGuard.EncodeTicket(returningTicket);
        using (var returningPreview = await SendAsync(HttpMethod.Get, "/handoff-preview", token, returningCookie))
        {
            Assert.Equal(HttpStatusCode.OK, returningPreview.StatusCode);
            using var body = JsonDocument.Parse(await returningPreview.Content.ReadAsStringAsync());
            Assert.Equal("matched", body.RootElement.GetProperty("linkState").GetString());
        }
        using (var anonymousContinue = await SendAsync(HttpMethod.Post, "/continue-linked",
            cookie: returningCookie, origin: Origin, subject: _providerSubject.ToString("D"),
            action: "continue-linked"))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousContinue.StatusCode);
        using (var wrongAction = await SendAsync(HttpMethod.Post, "/continue-linked",
            token, returningCookie, Origin, _providerSubject.ToString("D")))
            Assert.Equal(HttpStatusCode.Forbidden, wrongAction.StatusCode);
        using (var foreignContinue = await SendAsync(HttpMethod.Post, "/continue-linked",
            token, returningCookie, "https://other.invalid", _providerSubject.ToString("D"),
            action: "continue-linked"))
            Assert.Equal(HttpStatusCode.Forbidden, foreignContinue.StatusCode);
        using (var continued = await SendAsync(HttpMethod.Post, "/continue-linked",
            token, returningCookie, Origin, _providerSubject.ToString("D"), action: "continue-linked"))
        {
            Assert.Equal(HttpStatusCode.OK, continued.StatusCode);
            using var body = JsonDocument.Parse(await continued.Content.ReadAsStringAsync());
            Assert.True(body.RootElement.GetProperty("continued").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("access_token", out _));
            Assert.Single(continued.Headers.GetValues("Set-Cookie"));
        }
        using (var replayContinue = await SendAsync(HttpMethod.Post, "/continue-linked",
            token, returningCookie, Origin, _providerSubject.ToString("D"), action: "continue-linked"))
            Assert.Equal(HttpStatusCode.Conflict, replayContinue.StatusCode);

        await using var after = CreateDb();
        var user = await after.Users.SingleAsync();
        var record = await after.MehradIdentityLinks.SingleAsync();
        Assert.Equal(user.Id, record.UserId);
        Assert.Equal(_providerSubject, record.MehradSubject);
        Assert.Equal(_merchant, record.MerchantId);
        Assert.Equal(2, await after.MehradSsoHandoffs.CountAsync());
        Assert.Equal(2, await after.MehradSsoHandoffs.CountAsync(x => x.ConsumedAtUtc != null));
        Assert.Equal(1, await after.AuditEvents.CountAsync(x => x.Action == "identity.mehrad.linked"));
        Assert.Empty(await after.Memberships.ToListAsync());
        Assert.Equal(1, exchangeCalls);
        Assert.Equal(1, jwksCalls);

        // Natural-person donor identity rehearsal: no Moon account/session is
        // needed and no identity or payment authorization is persisted.
        app.Configuration["MehradSso:Enabled"] = "false";
        app.Configuration["MehradSso:IdentityProbeOnly"] = "true";
        expectedCode = "identity-fixture-code";
        using (var identityProbe = await SendAsync(HttpMethod.Get, "/callback?code=identity-fixture-code"))
        {
            Assert.Equal(HttpStatusCode.SeeOther, identityProbe.StatusCode);
            Assert.Equal("/projects", identityProbe.Headers.Location?.OriginalString);
            Assert.True(identityProbe.Headers.CacheControl?.NoStore == true);
            Assert.Equal("no-referrer", Assert.Single(identityProbe.Headers.GetValues("Referrer-Policy")));
            Assert.False(identityProbe.Headers.Contains("Set-Cookie"));
            Assert.Empty(await identityProbe.Content.ReadAsStringAsync());
        }
        using (var noPreview = await SendAsync(HttpMethod.Get, "/handoff-preview", token))
            Assert.Equal(HttpStatusCode.NotFound, noPreview.StatusCode);
        using (var noLink = await SendAsync(HttpMethod.Post, "/link-existing", token))
            Assert.Equal(HttpStatusCode.NotFound, noLink.StatusCode);
        using (var noContinue = await SendAsync(HttpMethod.Post, "/continue-linked", token))
            Assert.Equal(HttpStatusCode.NotFound, noContinue.StatusCode);

        expectedCode = "identity-invalid-fixture";
        tokenForExchange = SignToken(new SigningCredentials(
            new RsaSecurityKey(providerRsa) { KeyId = "fixture-rsa" }, SecurityAlgorithms.RsaSha256),
            MehradProviderEndpoints.Staging.ExpectedIssuer, Guid.NewGuid().ToString("D"),
            _providerSubject.ToString("D"), new Claim("token_type", "sso_id"));
        using (var invalid = await SendAsync(HttpMethod.Get, "/callback?code=identity-invalid-fixture"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Null(invalid.Headers.Location);
            Assert.False(invalid.Headers.Contains("Set-Cookie"));
            var diagnostic = await invalid.Content.ReadAsStringAsync();
            using var error = JsonDocument.Parse(diagnostic);
            Assert.Equal("invalid_mehrad_identity", error.RootElement.GetProperty("code").GetString());
            Assert.Equal("invalid_audience", error.RootElement.GetProperty("reason").GetString());
            Assert.Equal(2, error.RootElement.EnumerateObject().Count());
            Assert.DoesNotContain(_providerSubject.ToString("D"), diagnostic);
            Assert.DoesNotContain(expectedCode, diagnostic);
            Assert.DoesNotContain(tokenForExchange, diagnostic);
        }
        app.Configuration["MehradSso:Enabled"] = "true";
        using (var mixedMode = await SendAsync(HttpMethod.Get, "/callback?code=identity-invalid-fixture"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, mixedMode.StatusCode);
        Assert.Equal(3, exchangeCalls);
        Assert.Equal(3, jwksCalls);
        Assert.Equal(0, introspectionCalls);

        // Separate public-only route: an active access token does not establish
        // a Moon identity, even with no openid scope or ID token.
        app.Configuration["MehradSso:Enabled"] = "false";
        app.Configuration["MehradSso:IdentityProbeOnly"] = "false";
        app.Configuration["MehradSso:PublicCatalogProbeOnly"] = "true";
        expectedCode = "public-catalog-fixture";
        scopeForExchange = "profile";
        tokenForExchange = null;
        using (var publicEntry = await SendAsync(HttpMethod.Get, "/callback?code=public-catalog-fixture"))
        {
            Assert.Equal(HttpStatusCode.SeeOther, publicEntry.StatusCode);
            Assert.Equal("/projects", publicEntry.Headers.Location?.OriginalString);
            Assert.True(publicEntry.Headers.CacheControl?.NoStore == true);
            Assert.Equal("no-referrer", Assert.Single(publicEntry.Headers.GetValues("Referrer-Policy")));
            Assert.False(publicEntry.Headers.Contains("Set-Cookie"));
            Assert.Empty(await publicEntry.Content.ReadAsStringAsync());
        }
        expectedCode = "inactive-catalog-fixture";
        introspectionActive = false;
        using (var inactive = await SendAsync(HttpMethod.Get, "/callback?code=inactive-catalog-fixture"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
            Assert.Null(inactive.Headers.Location);
            Assert.False(inactive.Headers.Contains("Set-Cookie"));
        }
        app.Configuration["MehradSso:Enabled"] = "true";
        using (var mixed = await SendAsync(HttpMethod.Get, "/callback?code=inactive-catalog-fixture"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, mixed.StatusCode);
        using (var previewOff = await SendAsync(HttpMethod.Get, "/handoff-preview", token))
            Assert.Equal(HttpStatusCode.NotFound, previewOff.StatusCode);
        using (var linkOff = await SendAsync(HttpMethod.Post, "/link-existing", token))
            Assert.Equal(HttpStatusCode.NotFound, linkOff.StatusCode);
        using (var continueOff = await SendAsync(HttpMethod.Post, "/continue-linked", token))
            Assert.Equal(HttpStatusCode.NotFound, continueOff.StatusCode);
        Assert.Equal(5, exchangeCalls);
        Assert.Equal(3, jwksCalls);
        Assert.Equal(2, introspectionCalls);
        Assert.Equal(0, profileCalls);
        app.Configuration["MehradSso:Enabled"] = "false";
        app.Configuration["MehradSso:MobileAvailabilityProbe"] = "true";
        introspectionActive = true;
        expectedCode = "mobile-availability-fixture";
        using (var available = await SendAsync(HttpMethod.Get, "/callback?code=mobile-availability-fixture"))
        {
            Assert.Equal(HttpStatusCode.OK, available.StatusCode);
            Assert.True(available.Headers.CacheControl?.NoStore == true);
            Assert.False(available.Headers.Contains("Set-Cookie"));
            var body = await available.Content.ReadAsStringAsync();
            Assert.Contains("mobile_available_unverified", body);
            Assert.DoesNotContain(profileMobile!, body);
            Assert.DoesNotContain("ignored-fixture", body);
            Assert.DoesNotContain(_providerSubject.ToString("D"), body);
            Assert.DoesNotContain(expectedCode, body);
        }
        profileMobile = null;
        using (var missing = await SendAsync(HttpMethod.Get, "/callback?code=mobile-availability-fixture"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            Assert.Contains("mobile_missing", await missing.Content.ReadAsStringAsync());
        }
        profileMobile = "09123456789";
        profileSubject = Guid.NewGuid();
        using (var wrongSubject = await SendAsync(HttpMethod.Get, "/callback?code=mobile-availability-fixture"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongSubject.StatusCode);
            Assert.Contains("invalid_mehrad_access_status", await wrongSubject.Content.ReadAsStringAsync());
        }
        app.Configuration["MehradSso:PublicCatalogProbeOnly"] = "false";
        using (var disabledMobile = await SendAsync(HttpMethod.Get, "/callback?code=mobile-availability-fixture"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, disabledMobile.StatusCode);
        Assert.Equal(8, exchangeCalls);
        Assert.Equal(5, introspectionCalls);
        Assert.Equal(3, profileCalls);
        app.Configuration["MehradSso:MobileAvailabilityProbe"] = "false";
        app.Configuration["MehradSso:PublicCatalogProbeOnly"] = "true";
        app.Configuration["MehradSso:GuestMobileHandoffEnabled"] = "true";
        profileSubject = _providerSubject;
        profileMobile = "09123456789";
        expectedCode = "mobile-handoff-fixture";
        using (var candidate = await SendAsync(HttpMethod.Get, "/callback?code=mobile-handoff-fixture"))
        {
            Assert.Equal(HttpStatusCode.SeeOther, candidate.StatusCode);
            Assert.Equal("/projects", candidate.Headers.Location?.OriginalString);
            Assert.Empty(await candidate.Content.ReadAsStringAsync());
            var mobileCookie = Assert.Single(candidate.Headers.GetValues("Set-Cookie"));
            Assert.Contains(MehradGuestMobileHandoff.CookieName + "=", mobileCookie);
            Assert.Contains("httponly", mobileCookie.ToLowerInvariant());
            Assert.Contains("secure", mobileCookie.ToLowerInvariant());
            Assert.Contains("samesite=strict", mobileCookie.ToLowerInvariant());
            Assert.DoesNotContain(profileMobile, mobileCookie);
            Assert.DoesNotContain(_providerSubject.ToString("D"), mobileCookie);
        }
        app.Configuration["MehradSso:MobileAvailabilityProbe"] = "true";
        using (var conflicting = await SendAsync(HttpMethod.Get, "/callback?code=mobile-handoff-fixture"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, conflicting.StatusCode);
        Assert.Equal(9, exchangeCalls);
        Assert.Equal(6, introspectionCalls);
        Assert.Equal(4, profileCalls);
        Assert.Equal(3, jwksCalls);
        Assert.Equal(1, await after.Users.CountAsync());
        Assert.Equal(1, await after.MehradIdentityLinks.CountAsync());
        Assert.Equal(2, await after.MehradSsoHandoffs.CountAsync());
        Assert.Empty(await after.Memberships.ToListAsync());
        Assert.Equal(1, await after.AuditEvents.CountAsync(x => x.Action == "identity.mehrad.linked"));
    }

    private static string SignToken(SigningCredentials credentials, string issuer,
        string audience, string subject, params Claim[] additionalClaims)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer, audience,
            new[] { new Claim("sub", subject), new Claim("iat",
                new DateTimeOffset(now).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64) }.Concat(additionalClaims),
            now.AddSeconds(-5), now.AddMinutes(5), credentials));
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private MoonDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(_connectionString).Options);

    private sealed class FixtureHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
