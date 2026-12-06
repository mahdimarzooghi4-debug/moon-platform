using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.StartupRegistration;

public static class StartupBankAccountEndpoints
{
    private sealed record ShebaChange(string? Sheba);

    public static void MapStartupBankAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        const string path = "/api/v1/startup-panel/organizations/{organizationId:guid}/sheba";
        endpoints.MapGet(path, ReadAsync).RequireAuthorization();
        endpoints.MapPut(path, SaveAsync).RequireAuthorization();
    }

    private static async Task<IResult> ReadAsync(Guid organizationId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await CanManageAsync(db, caller, organizationId, ct))
            return Results.Forbid();

        var lastFour = await db.Database.SqlQuery<string>($"""
            SELECT right("Sheba", 4) AS "Value" FROM moon.startup_bank_accounts
            WHERE "OrganizationId" = {organizationId}
            """).SingleOrDefaultAsync(ct);
        return Results.Ok(new { lastFour });
    }

    private static async Task<IResult> SaveAsync(Guid organizationId, ShebaChange input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await CanManageAsync(db, caller, organizationId, ct))
            return Results.Forbid();

        var sheba = Normalize(input.Sheba);
        if (sheba is null)
            return Results.BadRequest(new { code = "invalid_startup_sheba" });

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO moon.startup_bank_accounts ("OrganizationId", "Sheba")
            VALUES ({organizationId}, {sheba})
            ON CONFLICT ("OrganizationId") DO UPDATE SET "Sheba" = EXCLUDED."Sheba"
            """, ct);
        return Results.Ok(new { lastFour = sheba[^4..] });
    }

    private static async Task<bool> CanManageAsync(MoonDbContext db, ClaimsPrincipal caller,
        Guid organizationId, CancellationToken ct)
    {
        var subject = caller.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !caller.HasClaim("roles", SystemRoles.Startup))
            return false;

        return await (from membership in db.Memberships.AsNoTracking()
            join organization in db.Organizations on membership.OrganizationId equals organization.Id
            join user in db.Users on membership.UserId equals user.Id
            where organization.Id == organizationId && organization.Type == "startup" && organization.Status == "active"
                && db.StartupApplications.Any(application => application.ActivatedOrganizationId == organization.Id
                    && application.Status == "approved")
                && membership.IsActive && membership.RoleId == SystemRoles.StartupId
                && user.IsActive && user.ExternalSubject == subject
            select membership.Id).AnyAsync(ct);
    }

    internal static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 96)
            return null;

        var value = new StringBuilder(26);
        foreach (var character in raw)
        {
            if (char.IsWhiteSpace(character)) continue;
            value.Append(character switch
            {
                >= '۰' and <= '۹' => (char)('0' + character - '۰'),
                >= '٠' and <= '٩' => (char)('0' + character - '٠'),
                _ => char.ToUpperInvariant(character)
            });
        }

        var sheba = value.ToString();
        if (sheba.Length != 26 || !sheba.StartsWith("IR", StringComparison.Ordinal)
            || !sheba.Skip(2).All(char.IsAsciiDigit))
            return null;

        var ibanDigits = sheba[4..] + "1827" + sheba.Substring(2, 2);
        var remainder = 0;
        foreach (var digit in ibanDigits)
            remainder = (remainder * 10 + digit - '0') % 97;
        return remainder == 1 ? sheba : null;
    }
}
