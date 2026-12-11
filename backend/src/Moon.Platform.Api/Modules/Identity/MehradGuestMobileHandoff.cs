using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Moon.Platform.Api.Integrations.Mehrad;

namespace Moon.Platform.Api.Modules.Identity;

// An encrypted, short-lived, unverified delivery hint, NOT a login or proof.
// Never reveal the mobile to an unsolicited callback browser. OTP is mandatory.
public static class MehradGuestMobileHandoff
{
    public const string CookieName = "__Host-moon-mehrad-guest-mobile";
    private const string Action = "guest-mobile-otp";
    private static readonly TimeSpan MaximumLifetime = TimeSpan.FromMinutes(5);

    private static ITimeLimitedDataProtector Protector(HttpContext context, MehradSsoRuntimeSettings settings) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Moon.Mehrad.GuestMobile.Unverified.v1", settings.MerchantId.ToString("D"),
                settings.PublicOrigin.GetLeftPart(UriPartial.Authority), "Staging")
            .ToTimeLimitedDataProtector();

    private static CookieOptions Options() => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true
    };

    internal static void Issue(HttpContext context, MehradSsoRuntimeSettings settings, MehradMobileCandidate candidate)
    {
        var now = DateTimeOffset.UtcNow;
        var expires = now.Add(MaximumLifetime);
        if (candidate.ExpiresAtUtc < expires) expires = candidate.ExpiresAtUtc;
        if (!Valid(candidate.Mobile) || expires <= now) return;
        var options = Options();
        options.MaxAge = expires - now;
        context.Response.Cookies.Append(CookieName,
            Protector(context, settings).Protect(candidate.Mobile!, expires), options);
    }

    public static void Clear(HttpContext context) => context.Response.Cookies.Delete(CookieName, Options());

    private static bool Valid(string? mobile) =>
        mobile is { Length: 11 } && mobile.StartsWith("09", StringComparison.Ordinal) &&
        mobile.All(char.IsAsciiDigit);

    public static string? Read(HttpContext context, IConfiguration config, bool explicitAction)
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
            var mobile = Protector(context, settings).Unprotect(value, out _);
            return Valid(mobile) ? mobile : null;
        }
        catch (CryptographicException) { return null; }
    }
}
