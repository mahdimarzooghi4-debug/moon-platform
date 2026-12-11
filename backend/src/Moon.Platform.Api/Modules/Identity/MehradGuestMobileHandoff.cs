using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Moon.Platform.Api.Integrations.Mehrad;

namespace Moon.Platform.Api.Modules.Identity;

// An encrypted, short-lived contact hint, NOT a login or browser-binding proof.
// The provider-contact-only mode records the owner's trust decision about
// Mehrad's mobile ownership verification, not the identity of this browser.
// Never disclose the number or grant financial/account authority.
public static class MehradGuestMobileHandoff
{
    public const string CookieName = "__Host-moon-mehrad-guest-mobile";
    private const string Action = "guest-mobile-otp";
    private static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(5);

    public static bool IsProviderContactOnly(IConfiguration config) =>
        config.GetValue<bool>("MehradSso:GuestMobileHandoffEnabled") &&
        config.GetValue<bool>("MehradSso:ProviderVerifiedContactOnly");

    private static ITimeLimitedDataProtector Protector(HttpContext context, MehradSsoRuntimeSettings settings,
        bool providerContactOnly) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(providerContactOnly ? "Moon.Mehrad.GuestMobile.ProviderContactOnly.v1"
                : "Moon.Mehrad.GuestMobile.Unverified.v1", settings.MerchantId.ToString("D"),
                settings.PublicOrigin.GetLeftPart(UriPartial.Authority), "Staging")
            .ToTimeLimitedDataProtector();

    private static CookieOptions Options() => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true
    };

    internal static void Issue(HttpContext context, MehradSsoRuntimeSettings settings, MehradMobileCandidate candidate,
        bool providerContactOnly)
    {
        var now = DateTimeOffset.UtcNow;
        var expires = now.Add(MaximumLifetime);
        if (candidate.ExpiresAtUtc < expires) expires = candidate.ExpiresAtUtc;
        if (!Valid(candidate.Mobile) || expires <= now) return;
        var options = Options();
        options.MaxAge = expires - now;
        context.Response.Cookies.Append(CookieName,
            Protector(context, settings, providerContactOnly).Protect(candidate.Mobile!, expires), options);
    }

    public static void Clear(HttpContext context) => context.Response.Cookies.Delete(CookieName, Options());

    private static bool Valid(string? mobile) =>
        mobile is { Length: 11 } && mobile.StartsWith("09", StringComparison.Ordinal) &&
        mobile.All(char.IsAsciiDigit);

    // No consumer can obtain a raw provider-contact-only mobile through the
    // existing OTP path. Only an availability boolean leaves this boundary.
    public static bool HasProviderContact(HttpContext context, IConfiguration config) =>
        IsProviderContactOnly(config) && ReadCore(context, config, false, true) is not null;

    public static string? Read(HttpContext context, IConfiguration config, bool explicitAction) =>
        IsProviderContactOnly(config) ? null : ReadCore(context, config, explicitAction, false);

    private static string? ReadCore(HttpContext context, IConfiguration config, bool explicitAction,
        bool providerContactOnly)
    {
        if (!config.GetValue<bool>("MehradSso:GuestMobileHandoffEnabled") ||
            config.GetValue<bool>("MehradSso:MobileAvailabilityProbe") ||
            !MehradSsoRequestGuard.CanExercisePublicCatalogProbe(config) ||
            !MehradSsoRequestGuard.TryReadConfiguration(config, out var settings) ||
            !MehradSsoRequestGuard.IsExpectedHttpsOrigin(context.Request, settings.PublicOrigin) ||
            (explicitAction && !MehradSsoRequestGuard.IsExplicitSameOriginConfirmation(
                context.Request, settings.PublicOrigin, Action)) ||
            !context.Request.Cookies.TryGetValue(CookieName, out var value) ||
            string.IsNullOrEmpty(value) || value.Length > 2048)
            return null;
        try
        {
            var mobile = Protector(context, settings, providerContactOnly).Unprotect(value, out _);
            return Valid(mobile) ? mobile : null;
        }
        catch (CryptographicException) { return null; }
    }
}
