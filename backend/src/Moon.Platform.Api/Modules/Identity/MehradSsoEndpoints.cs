using Microsoft.IdentityModel.Tokens;
using Moon.Platform.Api.Integrations.Mehrad;

namespace Moon.Platform.Api.Modules.Identity;

/// <summary>
/// Mehrad-initiated callback and explicit *existing account* confirmation only.
/// This integration does not issue Moon tokens or create Keycloak sessions.
/// All routes fail closed until a real merchant configuration is supplied.
/// </summary>
public static class MehradSsoEndpoints
{
    public const string HandoffCookieName = "__Host-moon-mehrad-handoff";
    public const string ConfirmationHeaderName = "X-Moon-Mehrad-Confirm";
    public const string ExpectedMehradSubjectHeader = "X-Moon-Mehrad-Subject";
    public const string ExpectedMoonSubjectHeader = "X-Moon-Account-Subject";

    public static IEndpointRouteBuilder MapMehradSsoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/integrations/mehrad/sso");
        group.MapGet("/callback", CallbackAsync);
        group.MapGet("/handoff-preview", HandoffPreviewAsync).RequireAuthorization();
        group.MapPost("/link-existing", LinkExistingAsync).RequireAuthorization();
        group.MapPost("/continue-linked", ContinueLinkedAsync).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> CallbackAsync(
        HttpContext context,
        IConfiguration config,
        MehradSsoTokenClient tokenClient,
        MehradIdTokenValidator idValidator,
        MehradIntrospectionClient introspection,
        MehradProfileClient profile,
        MehradSsoHandoffService handoffs,
        CancellationToken cancellationToken)
    {
        ApplyNoStoreHeaders(context.Response);
        var mobileProbe = config.GetValue<bool>("MehradSso:MobileAvailabilityProbe");
        var mobileHandoff = config.GetValue<bool>("MehradSso:GuestMobileHandoffEnabled");
        var providerContactOnly = config.GetValue<bool>("MehradSso:ProviderVerifiedContactOnly");
        if (providerContactOnly && !mobileHandoff)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if ((mobileProbe || mobileHandoff) &&
            (!MehradSsoRequestGuard.CanExercisePublicCatalogProbe(config) || (mobileProbe && mobileHandoff)))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        // Temporary transport-only rehearsal for the registered callback. No
        // provider exchange, credentials, database writes, cookie or login.
        if (config.GetValue<bool>("MehradSso:CallbackProbeOnly"))
        {
            if (!MehradSsoRequestGuard.TryReadProbeOrigin(config, out var probeOrigin))
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            if (!MehradSsoRequestGuard.IsExpectedHttpsOrigin(context.Request, probeOrigin))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!MehradSsoRequestGuard.TryReadAuthorizationCode(context.Request, out _))
                return Results.BadRequest(new { code = "invalid_authorization_code" });

            return Results.Text(
                "مسیر انتقال به سامانه ماه برقرار است.\nاین فقط آزمون دریافت درخواست است؛ هویت مهراد تأیید نشده و ورود به حساب انجام نشده است.",
                "text/plain; charset=utf-8");
        }

        var identityProbe = config.GetValue<bool>("MehradSso:IdentityProbeOnly");
        var publicCatalogProbe = config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly");
        if (publicCatalogProbe)
        {
            if (!MehradSsoRequestGuard.CanExercisePublicCatalogProbe(config))
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        else if (identityProbe)
        {
            if (!MehradSsoRequestGuard.CanExerciseIdentityProbe(config))
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        else if (!config.GetValue<bool>("MehradSso:Enabled")) return Results.NotFound();
        if (!MehradSsoRequestGuard.TryReadConfiguration(config, out var settings))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        // Do not trust Host/Forwarded headers to determine where to redirect.
        // Proxy deployments must independently pin/trust forwarded origins.
        if (!MehradSsoRequestGuard.IsExpectedHttpsOrigin(context.Request, settings.PublicOrigin))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!MehradSsoRequestGuard.TryReadAuthorizationCode(context.Request, out var code))
            return Results.BadRequest(new { code = "invalid_authorization_code" });

        if (mobileHandoff && context.Request.Cookies.ContainsKey(MehradGuestMobileHandoff.CookieName))
            MehradGuestMobileHandoff.Clear(context);

        try
        {
            var exchange = await tokenClient.ExchangeCodeAsync(
                settings.MerchantId, settings.ClientSecret, code, settings.Provider, cancellationToken);
            if (publicCatalogProbe)
            {
                // A separate public-only mode, never a fallback for failed ID-token
                // validation. No identity is asserted or propagated to Moon.
                if (mobileProbe)
                {
                    var availability = await profile.CheckMobileAvailabilityAsync(
                        exchange, settings.MerchantId, introspection, settings.Provider, cancellationToken);
                    // Fixed diagnostic only; not a mobile verification, account
                    // session, profile disclosure or payment permission.
                    var diagnosticCode = availability switch
                    {
                        MehradMobileAvailability.MobileAvailable => "mobile_available_unverified",
                        MehradMobileAvailability.MobileMissing => "mobile_missing",
                        MehradMobileAvailability.MissingProfileScope => "missing_profile_scope",
                        MehradMobileAvailability.MobileInvalidFormat => "mobile_invalid_format",
                        _ => "invalid_mehrad_access_status"
                    };
                    return availability == MehradMobileAvailability.MobileAvailable
                        ? Results.Ok(new { code = diagnosticCode }) : Results.BadRequest(new { code = diagnosticCode });
                }
                if (mobileHandoff)
                {
                    var candidate = await profile.ReadMobileCandidateAsync(
                        exchange, settings.MerchantId, introspection, settings.Provider, cancellationToken);
                    if (candidate.Availability == MehradMobileAvailability.InvalidAccessStatus)
                        return Results.BadRequest(new { code = "invalid_mehrad_access_status" });
                    if (candidate.Availability == MehradMobileAvailability.MobileAvailable)
                        MehradGuestMobileHandoff.Issue(context, settings, candidate, providerContactOnly);
                    // Absent/invalid-format mobile still allows public browsing and manual OTP.
                }
                else if (!await introspection.IsActiveForPublicCatalogAsync(
                    exchange, settings.MerchantId, settings.Provider, cancellationToken))
                    return Results.BadRequest(new { code = "invalid_mehrad_access_status" });
                context.Response.Headers.Location = "/projects";
                context.Response.StatusCode = StatusCodes.Status303SeeOther;
                return Results.Empty;
            }
            var identity = await idValidator.ValidateAsync(exchange, settings.MerchantId, settings.Provider, cancellationToken);
            // A natural-person benefactor uses Moon's existing public journey.
            // Verify the provider response only: no account, link, role, token,
            // private contribution history, payment authority or handoff.
            if (identityProbe)
            {
                // Fixed same-origin public destination. No provider data in the
                // URL, no success interstitial, no cookie or account authority.
                context.Response.Headers.Location = "/projects";
                context.Response.StatusCode = StatusCodes.Status303SeeOther;
                return Results.Empty;
            }
            var ticket = await handoffs.IssueAsync(identity, settings.MerchantId, cancellationToken);
            var maxAge = ticket.ExpiresAtUtc - DateTimeOffset.UtcNow;
            if (maxAge <= TimeSpan.Zero)
                return Results.BadRequest(new { code = "expired_identity" });

            context.Response.Cookies.Append(
                HandoffCookieName,
                MehradSsoRequestGuard.EncodeTicket(ticket),
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Strict,
                    Path = "/",
                    MaxAge = maxAge,
                    IsEssential = true
                });
            // No token, authorization code, or proof in the redirect URL.
            context.Response.Headers.Location = "/mehrad/confirm";
            context.Response.StatusCode = StatusCodes.Status303SeeOther;
            return Results.Empty;
        }
        catch (MehradProviderFailure failure)
        {
            // Fixed local responses; never propagate provider messages, codes or credentials.
            return failure.Kind == MehradFailureKind.InvalidGrant
                ? Results.BadRequest(new { code = "mehrad_reentry_required" })
                : Results.StatusCode(StatusCodes.Status502BadGateway);
        }
        catch (HttpRequestException)
        {
            // Never return upstream response bodies or sensitive codes to the browser.
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (SecurityTokenException failure)
        {
            // Only the mutually exclusive Staging identity rehearsal exposes
            // an allowlisted reason. Do not serialize exception text or claims.
            if (publicCatalogProbe)
                return Results.BadRequest(new { code = "invalid_mehrad_access_status" });
            if (identityProbe)
                return Results.BadRequest(new
                {
                    code = "invalid_mehrad_identity",
                    reason = MehradIdentityDiagnostics.Classify(failure)
                });
            return Results.BadRequest(new { code = "invalid_mehrad_identity" });
        }
    }

    private static async Task<IResult> HandoffPreviewAsync(
        HttpContext context,
        IConfiguration config,
        IHostEnvironment environment,
        MehradSsoHandoffService handoffs,
        MehradAccountLinkService linker,
        CancellationToken cancellationToken)
    {
        ApplyNoStoreHeaders(context.Response);
        if (config.GetValue<bool>("MehradSso:CallbackProbeOnly") ||
            config.GetValue<bool>("MehradSso:IdentityProbeOnly") ||
            config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly") ||
            !config.GetValue<bool>("MehradSso:Enabled")) return Results.NotFound();
        if (!MehradSsoRequestGuard.TryReadConfiguration(config, out var settings))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (!MehradSsoRequestGuard.IsExpectedHttpsOrigin(context.Request, settings.PublicOrigin))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        // A Keycloak bearer token and a host-only HttpOnly cookie are both needed.
        // Proof, provider tokens and unverified profile data never enter the response.
        if (!context.Request.Cookies.TryGetValue(HandoffCookieName, out var cookie) ||
            !MehradSsoRequestGuard.TryDecodeTicket(cookie, out var handoffId, out var proof))
            return Results.BadRequest(new { code = "missing_handoff" });

        var preview = await handoffs.PreviewAsync(
            handoffId, settings.MerchantId, proof, cancellationToken);
        if (preview is null)
            return Results.StatusCode(StatusCodes.Status410Gone);

        var state = await linker.InspectExistingLinkAsync(
            context.User, settings.MerchantId, preview.MehradSubject, cancellationToken);
        if (state == MehradExistingLinkState.AccountUnavailable)
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        return Results.Ok(new
        {
            mehradSubject = preview.MehradSubject.ToString("D"),
            expiresAtUtc = preview.ExpiresAtUtc,
            linkState = state switch
            {
                MehradExistingLinkState.Matched => "matched",
                MehradExistingLinkState.Unlinked => MehradSsoRequestGuard.CanExerciseSyntheticLinking(
                    config, environment.EnvironmentName, settings.Provider) ? "unlinked" : "linking_blocked",
                _ => "conflict"
            }
        });
    }

    private static Task<IResult> LinkExistingAsync(
        HttpContext context, IConfiguration config, IHostEnvironment environment,
        MehradSsoHandoffService handoffs, MehradAccountLinkService linker, CancellationToken cancellationToken) =>
        ConfirmAsync(context, config, environment, handoffs, linker, false, cancellationToken);

    private static Task<IResult> ContinueLinkedAsync(
        HttpContext context, IConfiguration config, IHostEnvironment environment,
        MehradSsoHandoffService handoffs, MehradAccountLinkService linker, CancellationToken cancellationToken) =>
        ConfirmAsync(context, config, environment, handoffs, linker, true, cancellationToken);

    private static async Task<IResult> ConfirmAsync(
        HttpContext context, IConfiguration config, IHostEnvironment environment,
        MehradSsoHandoffService handoffs, MehradAccountLinkService linker, bool continueOnly,
        CancellationToken cancellationToken)
    {
        ApplyNoStoreHeaders(context.Response);
        if (config.GetValue<bool>("MehradSso:CallbackProbeOnly") ||
            config.GetValue<bool>("MehradSso:IdentityProbeOnly") ||
            config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly") ||
            !config.GetValue<bool>("MehradSso:Enabled")) return Results.NotFound();
        if (!MehradSsoRequestGuard.TryReadConfiguration(config, out var settings))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (!MehradSsoRequestGuard.IsExpectedHttpsOrigin(context.Request, settings.PublicOrigin) ||
            !MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(context.Request, settings.PublicOrigin,
                continueOnly ? "continue-linked" : "link-account"))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        // #458: independent Moon authentication plus a signed provider UUID
        // does not prove that the unsolicited callback belongs to this user.
        // Preserve the synthetic rehearsal only; never create a real link.
        if (!continueOnly && !MehradSsoRequestGuard.CanExerciseSyntheticLinking(
            config, environment.EnvironmentName, settings.Provider))
            return Results.Conflict(new { code = "mehrad_linking_blocked" });

        // An authenticated Keycloak bearer token is REQUIRED by RequireAuthorization.
        // Cookie alone never authorizes an action.
        if (!context.Request.Cookies.TryGetValue(HandoffCookieName, out var cookie) ||
            !MehradSsoRequestGuard.TryDecodeTicket(cookie, out var handoffId, out var proof))
            return Results.BadRequest(new { code = "missing_handoff" });

        // Bind explicit confirmation to the exact two identities shown on screen.
        // Another browser tab can replace the cookie, but cannot change the confirmed subject.
        if (!MehradSsoRequestGuard.TryReadConfirmedSubjects(context.Request, context.User, out var expectedSubject))
            return Results.BadRequest(new { code = "confirmation_identity_mismatch" });
        var preview = await handoffs.PreviewAsync(handoffId, settings.MerchantId, proof, cancellationToken);
        if (preview is null || preview.MehradSubject != expectedSubject)
            return Results.Conflict(new { code = "handoff_changed" });

        // The continuation command cannot create or change a link, even if a stale
        // or malicious client submits the wrong action. Check before consumption.
        if (continueOnly && await linker.InspectExistingLinkAsync(
            context.User, settings.MerchantId, expectedSubject, cancellationToken)
            != MehradExistingLinkState.Matched)
            return Results.Conflict(new { code = "account_link_conflict" });

        var verified = await handoffs.ConsumeAsync(
            handoffId, settings.MerchantId, proof, cancellationToken);
        // Clear even after failed proof; a new handoff requires re-entry from Mehrad.
        context.Response.Cookies.Delete(HandoffCookieName, new CookieOptions
        {
            Path = "/",
            Secure = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict
        });
        if (verified is null || verified.MehradSubject != expectedSubject)
            return Results.BadRequest(new { code = "expired_or_consumed_handoff" });

        if (continueOnly)
        {
            // Recheck the exact active link after the one-use proof was consumed.
            // No new session, role, token, identity link or account is created.
            var state = await linker.InspectExistingLinkAsync(
                context.User, verified.MerchantId, verified.MehradSubject, cancellationToken);
            return state == MehradExistingLinkState.Matched
                ? Results.Ok(new { continued = true })
                : Results.Conflict(new { code = "account_link_conflict" });
        }

        var outcome = await linker.LinkFromConsumedHandoffAsync(
            context.User, verified, context.TraceIdentifier, cancellationToken);
        return outcome switch
        {
            MehradAccountLinkOutcome.Linked or MehradAccountLinkOutcome.AlreadyLinked =>
                Results.Ok(new { linked = true }),
            MehradAccountLinkOutcome.Conflict =>
                Results.Conflict(new { code = "account_link_conflict" }),
            MehradAccountLinkOutcome.MoonUserInactive =>
                Results.StatusCode(StatusCodes.Status403Forbidden),
            MehradAccountLinkOutcome.MoonUserNotFound =>
                Results.BadRequest(new { code = "moon_account_not_synced" }),
            _ => Results.BadRequest(new { code = "invalid_identity" })
        };
    }

    private static void ApplyNoStoreHeaders(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        response.Headers.Pragma = "no-cache";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["X-Content-Type-Options"] = "nosniff";
    }
}

public sealed record MehradSsoRuntimeSettings(
    Guid MerchantId, string ClientSecret, Uri PublicOrigin, MehradProviderEndpoints Provider);

/// <summary>Pure HTTP/config boundary policy; unit-testable without real merchant secrets.</summary>
public static class MehradSsoRequestGuard
{
    public static bool TryReadConfiguration(IConfiguration config, out MehradSsoRuntimeSettings settings)
    {
        settings = default!;
        var idText = config["MehradSso:MerchantId"];
        var secret = config["MehradSso:ClientSecret"];
        var origin = config["MehradSso:PublicOrigin"];
        if (!MehradProviderEndpoints.TryResolve(config["MehradSso:Environment"], out var provider))
            return false;
        if (!Guid.TryParse(idText, out var id) || id == Guid.Empty ||
            string.IsNullOrWhiteSpace(secret) ||
            !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            uri.AbsolutePath != "/" ||
            uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 ||
            uri.UserInfo.Length != 0)
            return false;
        settings = new MehradSsoRuntimeSettings(id, secret, uri, provider);
        return true;
    }

    // Deliberately narrower than the integration feature flag. This is a
    // test-fixture gate, not a configurable approval for live account linking.
    public static bool CanExerciseSyntheticLinking(
        IConfiguration config, string environmentName, MehradProviderEndpoints provider) =>
        string.Equals(environmentName, "Testing", StringComparison.Ordinal) &&
        ReferenceEquals(provider, MehradProviderEndpoints.Staging) &&
        config.GetValue<bool>("MehradSso:AllowSyntheticLinking");

    // Probe and operational SSO are mutually exclusive. No merchant secrets
    // are required for testing delivery of the callback.
    public static bool TryReadProbeOrigin(IConfiguration config, out Uri origin)
    {
        origin = default!;
        if (!config.GetValue<bool>("MehradSso:CallbackProbeOnly") ||
            config.GetValue<bool>("MehradSso:Enabled") ||
            config.GetValue<bool>("MehradSso:IdentityProbeOnly") ||
            config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly") ||
            config.GetValue<bool>("MehradSso:AllowSyntheticLinking") ||
            !string.Equals(config["MehradSso:Environment"], "Staging", StringComparison.Ordinal) ||
            !Uri.TryCreate(config["MehradSso:PublicOrigin"], UriKind.Absolute, out var candidate) ||
            candidate.Scheme != Uri.UriSchemeHttps || candidate.AbsolutePath != "/" ||
            candidate.Query.Length != 0 || candidate.Fragment.Length != 0 || candidate.UserInfo.Length != 0)
            return false;
        origin = candidate;
        return true;
    }

    public static bool CanExerciseIdentityProbe(IConfiguration config) =>
        config.GetValue<bool>("MehradSso:IdentityProbeOnly") &&
        !config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly") &&
        !config.GetValue<bool>("MehradSso:CallbackProbeOnly") &&
        !config.GetValue<bool>("MehradSso:Enabled") &&
        !config.GetValue<bool>("MehradSso:AllowSyntheticLinking") &&
        string.Equals(config["MehradSso:Environment"], "Staging", StringComparison.Ordinal);

    public static bool CanExercisePublicCatalogProbe(IConfiguration config) =>
        config.GetValue<bool>("MehradSso:PublicCatalogProbeOnly") &&
        !config.GetValue<bool>("MehradSso:IdentityProbeOnly") &&
        !config.GetValue<bool>("MehradSso:CallbackProbeOnly") &&
        !config.GetValue<bool>("MehradSso:Enabled") &&
        !config.GetValue<bool>("MehradSso:AllowSyntheticLinking") &&
        string.Equals(config["MehradSso:Environment"], "Staging", StringComparison.Ordinal);

    public static bool IsExpectedHttpsOrigin(HttpRequest request, Uri publicOrigin)
    {
        if (!request.IsHttps) return false;
        if (!Uri.TryCreate($"{request.Scheme}://{request.Host.Value}/", UriKind.Absolute, out var actual))
            return false;
        return string.Equals(
            actual.GetLeftPart(UriPartial.Authority),
            publicOrigin.GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsExplicitSameOriginConfirmation(HttpRequest request, Uri publicOrigin,
        string expectedAction = "link-account")
    {
        var origin = request.Headers.Origin.ToString();
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var submitted) ||
            submitted.AbsolutePath != "/" || submitted.Query.Length != 0 ||
            submitted.Fragment.Length != 0 || submitted.UserInfo.Length != 0 ||
            !string.Equals(submitted.GetLeftPart(UriPartial.Authority),
                publicOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            return false;

        var confirm = request.Headers[MehradSsoEndpoints.ConfirmationHeaderName];
        return confirm.Count == 1 && confirm[0] == expectedAction;
    }

    public static bool TryReadConfirmedSubjects(HttpRequest request, System.Security.Claims.ClaimsPrincipal principal,
        out Guid mehradSubject)
    {
        mehradSubject = Guid.Empty;
        var provider = request.Headers[MehradSsoEndpoints.ExpectedMehradSubjectHeader];
        var moon = request.Headers[MehradSsoEndpoints.ExpectedMoonSubjectHeader];
        var authenticatedSubject = principal.FindFirst("sub")?.Value;
        return principal.Identity?.IsAuthenticated == true &&
            provider.Count == 1 && Guid.TryParseExact(provider[0], "D", out mehradSubject) &&
            mehradSubject != Guid.Empty && moon.Count == 1 &&
            !string.IsNullOrWhiteSpace(authenticatedSubject) &&
            string.Equals(moon[0], authenticatedSubject, StringComparison.Ordinal);
    }

    public static bool TryReadAuthorizationCode(HttpRequest request, out string code)
    {
        code = "";
        var values = request.Query["code"];
        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) ||
            values[0]!.Length > 512)
            return false;
        code = values[0]!;
        return true;
    }

    public static string EncodeTicket(MehradHandoffTicket ticket) =>
        ticket.Id.ToString("N") + "." + ticket.Proof;

    public static bool TryDecodeTicket(string? cookie, out Guid id, out string proof)
    {
        id = Guid.Empty;
        proof = "";
        if (cookie is null || cookie.Length != 97 || cookie[32] != '.' ||
            !Guid.TryParseExact(cookie[..32], "N", out id))
            return false;

        var candidate = cookie[33..];
        if (candidate.Length != 64 || !candidate.All(c =>
            c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            id = Guid.Empty;
            return false;
        }

        proof = candidate;
        return true;
    }
}
