using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

internal sealed record PrincipalManagerMember(Guid Id, string Role, bool Staged);

// Compatibility admission for the existing appointment lifecycle. A staged
// role must be explicit, unambiguous and scoped; never infer it from old
// product_owner/supervisor membership or an accepted event.
internal static class PrincipalManagerMembership
{
    internal static async Task<PrincipalManagerMember?> ResolveAsync(MoonDbContext db,
        string scope, Guid org, Guid user, CancellationToken ct)
    {
        if (org == Guid.Empty || user == Guid.Empty ||
            (scope != "aineh" && scope != PrincipalDesignationHistory.OrganizationScope(org))) return null;
        var aineh = scope == "aineh";
        var legacyId = aineh ? SystemRoles.ProductOwnerId : SystemRoles.SupervisorId;
        var legacyCode = aineh ? SystemRoles.ProductOwner : SystemRoles.Supervisor;
        var stagedId = aineh ? SystemRoles.CreativeHouseManagerId : SystemRoles.OrganizationManagerId;
        var stagedCode = aineh ? AccountRoleContract.CreativeHouseManager : AccountRoleContract.OrganizationManager;
        // Caller holds the common scope/identity locks for consequential commands.
        var memberships = await (from m in db.Memberships.AsNoTracking()
            join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where m.UserId == user && m.IsActive
            select new { m.Id, m.OrganizationId, m.RoleId, r.Code }).ToListAsync(ct);
        bool hasStaged = memberships.Any(m => AccountRoleContract.IsStagedRole(m.Code)
            || m.RoleId == SystemRoles.CreativeHouseManagerId || m.RoleId == SystemRoles.OrganizationManagerId
            || m.RoleId == SystemRoles.CreativeHouseUserId || m.RoleId == SystemRoles.OrganizationUserId
            || m.RoleId == SystemRoles.MoonInternalUserId);
        if (hasStaged)
        {
            // No fallback from staged identities to ambiguous legacy admission.
            var scoped = memberships.Where(m => m.OrganizationId == org).ToArray();
            return scoped.Length == 1 && scoped[0].RoleId == stagedId && scoped[0].Code == stagedCode
                ? new(scoped[0].Id, stagedCode, true) : null;
        }
        var legacy = memberships.SingleOrDefault(m => m.OrganizationId == org &&
            m.RoleId == legacyId && m.Code == legacyCode);
        return legacy is null ? null : new(legacy.Id, legacyCode, false);
    }

    internal static bool MatchesCaller(PrincipalManagerMember member, ClaimsPrincipal caller)
    {
        var roles = caller.FindAll("roles").Select(c => c.Value).ToArray();
        if (!member.Staged) return !roles.Any(AccountRoleContract.IsStagedRole)
            && roles.Contains(member.Role, StringComparer.Ordinal);
        var kind = member.Role == AccountRoleContract.CreativeHouseManager
            ? GovernedAccountKind.CreativeHouseManager : GovernedAccountKind.OrganizationManager;
        return AccountRoleContract.MatchesBusinessRole(kind, roles);
    }
}
