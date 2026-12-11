using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

// Guest verification is deliberately not login, account provisioning, or payment admission.
// No password, Keycloak token, phone number, or plaintext OTP is stored in this table.
public static class GuestCheckoutMobileEndpoints
{
    public sealed record SendRequest(string? Mobile, bool FromMehrad = false);
    public sealed record VerifyRequest(Guid ChallengeId, string? Mobile, string Code, bool FromMehrad = false);
    public sealed record SentChallenge(Guid ChallengeId, DateTimeOffset ExpiresAtUtc);
    private sealed record Settings(byte[] Key, string Template, string Parameter);
    private sealed class ChallengeRow
    {
        public string CodeDigest { get; set; } = "";
        public DateTimeOffset CodeExpiresUtc { get; set; }
        public bool Sent { get; set; }
        public bool Superseded { get; set; }
        public DateTimeOffset? VerifiedUtc { get; set; }
        public int Attempts { get; set; }
    }

    public static void MapGuestCheckoutMobileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        const string path = "/api/v1/public/projects/{projectId:guid}/guest-mobile";
        endpoints.MapGet(path, StatusAsync).AllowAnonymous();
        endpoints.MapPost(path + "/send", SendAsync).AllowAnonymous();
        endpoints.MapPost(path + "/verify", VerifyAsync).AllowAnonymous();
    }

    private static Settings? Configuration(IConfiguration config)
    {
        if (!config.GetValue<bool>("ExternalServices:Sms:GuestCheckoutEnabled")
            || !string.Equals(config["ExternalServices:Sms:Provider"], "SmsIr", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(config["ExternalServices:Sms:ApiKey"])
            || !int.TryParse(config["ExternalServices:Sms:LoginTemplateId"], NumberStyles.None, CultureInfo.InvariantCulture, out var template)
            || template <= 0 || config["ExternalServices:Sms:LoginCodeParameter"] is not { Length: > 0 and <= 64 } parameter
            || !parameter.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            return null;
        try
        {
            var key = Convert.FromBase64String(config["ExternalServices:Sms:GuestCheckoutHmacKey"] ?? "");
            return key.Length == 32 ? new(key, template.ToString(CultureInfo.InvariantCulture), parameter) : null;
        }
        catch (FormatException) { return null; }
    }

    private static bool ValidMobile(string? mobile) => mobile is { Length: 11 }
        && mobile.StartsWith("09", StringComparison.Ordinal) && mobile.All(char.IsAsciiDigit);
    private static string Digest(Settings settings, string value) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(settings.Key, Encoding.UTF8.GetBytes(value)));
    private static string CodeDigest(Settings settings, Guid project, Guid challenge, string mobile, string code) =>
        Digest(settings, $"guest-code:{project:D}:{challenge:D}:{mobile}:{code}");
    private static IPAddress ClientAddress(HttpContext context, IConfiguration config)
    {
        var remote = context.Connection.RemoteIpAddress ?? IPAddress.None;
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (!IPAddress.TryParse(config["ReverseProxy:TrustedProxyIp"], out var proxy) || !remote.Equals(proxy)) return remote;
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString().Split(',').Last().Trim();
        if (!IPAddress.TryParse(forwarded, out var address)) return remote;
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }
    private static async Task<bool> IsOpenAsync(MoonDbContext db, Guid projectId, CancellationToken ct)
    {
        var card = (await PublicProjectCatalog.ListAsync(db, projectId, ct)).SingleOrDefault();
        if (card is null || card.IsClosed || string.IsNullOrWhiteSpace(card.ReceivingOrganization)) return false;
        if (DateTimeOffset.UtcNow >= FundingCalendar.ClosesAtUtc(card.PublishedAtUtc)) return false;
        var key = projectId.ToString("D");
        return !await db.AuditEvents.AsNoTracking().AnyAsync(x => x.SubjectType == "project" && x.SubjectId == key
            && (x.Action == DirectFundingClosure.Action || x.Action == "execution.start.authorized"), ct);
    }

    public static async Task<IResult> StatusAsync(Guid projectId, HttpContext context, MoonDbContext db,
        IConfiguration config, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var smsConfigured = Configuration(config) is not null;
        var providerContact = MehradGuestMobileHandoff.HasProviderContact(context, config);
        var open = (smsConfigured || providerContact) && await IsOpenAsync(db, projectId, ct);
        var available = smsConfigured && open;
        return Results.Ok(new { available, mehradMobileAvailable = available &&
            MehradGuestMobileHandoff.Read(context, config, explicitAction: false) is not null,
            // Provider contact is distinct from verified ownership in this browser.
            // No verified OTP row, guest login, receipt contact or payment permission.
            mehradProviderContactAvailable = open && providerContact });
    }

    private static Task<int> LockAsync(MoonDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"moon.guest-checkout-otp"},0))", ct);

    public static async Task<IResult> SendAsync(Guid projectId, SendRequest input, HttpContext context,
        MoonDbContext db, IConfiguration config, ISmsProvider provider, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var mobile = input.FromMehrad
            ? (input.Mobile is null ? MehradGuestMobileHandoff.Read(context, config, explicitAction: true) : null)
            : input.Mobile;
        if (!ValidMobile(mobile) || projectId == Guid.Empty) return Results.BadRequest();
        if (Configuration(config) is not { } settings) return Results.StatusCode(503);
        if (!await IsOpenAsync(db, projectId, ct)) return Results.Conflict();
        var phone = Digest(settings, "guest-mobile:" + mobile);
        var address = Digest(settings, "guest-ip:" + ClientAddress(context, config));
        var challenge = Guid.NewGuid();
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var digest = CodeDigest(settings, projectId, challenge, mobile!, code);
        DateTimeOffset expires;
        // Same conservative send/attempt bounds as the registration verifier, but durable across replicas.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await LockAsync(db, ct);
            var now = DateTimeOffset.UtcNow;
            expires = now.AddMinutes(2);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM moon.guest_checkout_mobile_challenges WHERE "CreatedAtUtc" < {now.AddHours(-1)}
                """, ct);
            var total = await db.Database.SqlQuery<long>($"""
                SELECT count(*) AS "Value" FROM moon.guest_checkout_mobile_challenges WHERE "CreatedAtUtc" > {now.AddMinutes(-10)}
                """).SingleAsync(ct);
            var fromIp = await db.Database.SqlQuery<long>($"""
                SELECT count(*) AS "Value" FROM moon.guest_checkout_mobile_challenges
                WHERE "AddressDigest"={address} AND "CreatedAtUtc" > {now.AddMinutes(-10)}
                """).SingleAsync(ct);
            var fromPhone = await db.Database.SqlQuery<long>($"""
                SELECT count(*) AS "Value" FROM moon.guest_checkout_mobile_challenges WHERE "MobileDigest"={phone}
                """).SingleAsync(ct);
            var recent = await db.Database.SqlQuery<long>($"""
                SELECT count(*) AS "Value" FROM moon.guest_checkout_mobile_challenges
                WHERE "MobileDigest"={phone} AND "CreatedAtUtc" > {now.AddMinutes(-1)}
                """).SingleAsync(ct);
            if (total >= 50 || fromIp >= 5 || fromPhone >= 5 || recent != 0)
            {
                // Commit only expired-row cleanup; do not extend the retention window on rejection.
                await tx.CommitAsync(ct);
                return Results.StatusCode(429);
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE moon.guest_checkout_mobile_challenges SET "Superseded"=true
                WHERE "ProjectId"={projectId} AND "MobileDigest"={phone}
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO moon.guest_checkout_mobile_challenges
                ("Id","ProjectId","MobileDigest","AddressDigest","CodeDigest","CreatedAtUtc","CodeExpiresUtc")
                VALUES ({challenge},{projectId},{phone},{address},{digest},{now},{expires})
                """, ct);
            await tx.CommitAsync(ct);
        }
        // Never hold the database lock over the external network. Uncertain delivery stays unverified.
        var sent = await provider.SendOtpAsync(mobile!, settings.Template,
            new Dictionary<string, string> { [settings.Parameter] = code }, ct);
        if (!sent.Accepted) return Results.StatusCode(503);
        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE moon.guest_checkout_mobile_challenges SET "Sent"=true
            WHERE "Id"={challenge} AND NOT "Superseded" AND "CodeExpiresUtc" > {DateTimeOffset.UtcNow}
            """, ct);
        return updated == 1 ? Results.Ok(new SentChallenge(challenge, expires)) : Results.StatusCode(503);
    }

    public static async Task<IResult> VerifyAsync(Guid projectId, VerifyRequest input, HttpContext context,
        MoonDbContext db, IConfiguration config, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var mobile = input.FromMehrad
            ? (input.Mobile is null ? MehradGuestMobileHandoff.Read(context, config, explicitAction: true) : null)
            : input.Mobile;
        if (!ValidMobile(mobile) || input.ChallengeId == Guid.Empty || projectId == Guid.Empty
            || input.Code is not { Length: 6 } || !input.Code.All(char.IsAsciiDigit)) return Results.BadRequest();
        if (Configuration(config) is not { } settings) return Results.StatusCode(503);
        if (!await IsOpenAsync(db, projectId, ct)) return Results.Conflict();
        var phone = Digest(settings, "guest-mobile:" + mobile);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        var row = await db.Database.SqlQuery<ChallengeRow>($"""
            SELECT "CodeDigest","CodeExpiresUtc","Sent","Superseded","VerifiedUtc","Attempts"
            FROM moon.guest_checkout_mobile_challenges
            WHERE "Id"={input.ChallengeId} AND "ProjectId"={projectId} AND "MobileDigest"={phone}
            """).SingleOrDefaultAsync(ct);
        if (row is null || !row.Sent || row.Superseded || row.VerifiedUtc is not null
            || row.CodeExpiresUtc <= now || row.Attempts >= 5) return Results.BadRequest();
        var digest = CodeDigest(settings, projectId, input.ChallengeId, mobile!, input.Code);
        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(digest), Encoding.ASCII.GetBytes(row.CodeDigest));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE moon.guest_checkout_mobile_challenges
            SET "Attempts"="Attempts"+1, "VerifiedUtc"=CASE WHEN {matches} THEN {now} ELSE NULL END
            WHERE "Id"={input.ChallengeId}
            """, ct);
        await tx.CommitAsync(ct);
        return matches ? Results.NoContent() : Results.BadRequest();
    }
}
