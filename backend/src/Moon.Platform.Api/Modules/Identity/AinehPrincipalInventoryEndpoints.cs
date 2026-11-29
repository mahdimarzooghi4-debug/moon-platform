using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record AinehContextInventory(Guid OrganizationId, string Name, string Status);
public sealed record AinehMembershipInventory(Guid MembershipId, Guid UserId, Guid OrganizationId, string? DisplayName);
public sealed record AinehPrincipalInventoryView(
    IReadOnlyList<AinehContextInventory> Contexts,
    IReadOnlyList<AinehMembershipInventory> ActiveCanonicalMemberships,
    bool AppointmentEnabled,
    IReadOnlyList<string> Blockers);

public static class AinehPrincipalInventoryEndpoints
{
    // Central oversight only: these are membership facts, not a list of persons
    // authorized to appoint, be appointed, approve projects or delegate decisions.
    public static async Task<IResult> ReadAsync(ClaimsPrincipal principal, HttpContext http,
        MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.SystemAdmin))
            return Results.Forbid();

        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct)
            : null;
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.ExternalSubject == subject && x.IsActive, ct))
            return Results.Forbid();

        var contexts = await db.Organizations.AsNoTracking().Where(x => x.Type == "creative_house")
            .OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new AinehContextInventory(x.Id, x.Name, x.Status)).ToListAsync(ct);

        var memberships = await (
            from membership in db.Memberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            join house in db.Organizations.AsNoTracking() on membership.OrganizationId equals house.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.IsActive && membership.IsActive && house.Type == "creative_house" && house.Status == "active"
                && role.Id == SystemRoles.ProductOwnerId && role.Code == SystemRoles.ProductOwner
            orderby house.Id, user.Id, membership.Id
            select new AinehMembershipInventory(membership.Id, user.Id, house.Id, user.DisplayName))
            .ToListAsync(ct);

        List<string> blockers = ["moon_principal_bootstrap_contract_pending",
            "principal_designation_lifecycle_pending", "sensitive_permission_catalog_pending"];
        if (contexts.Count != 1 || contexts[0].Status != "active")
            blockers.Add("single_active_aineh_context_not_established");
        if (memberships.Count == 0)
            blockers.Add("no_active_canonical_membership_observed");
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.Ok(new AinehPrincipalInventoryView(contexts, memberships, false, blockers));
    }
}
