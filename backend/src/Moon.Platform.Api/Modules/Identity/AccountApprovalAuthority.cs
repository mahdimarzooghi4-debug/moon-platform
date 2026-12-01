using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// Business account categories, not Keycloak roles, membership role codes or
// permission grants. Do not bind a client-provided category to arbitrary roles.
public enum AccountApprovalTarget
{
    CreativeHouseManager = 1,
    OrganizationManager,
    CompanyRepresentative,
    StartupRepresentative,
    InternalMoonUser,
    InternalCreativeHouseUser,
    InternalOrganizationUser
}

// DEC-0008 (2026-12-01). The caller must derive target category and target
// context from the authoritative account/application record. Representative
// approvals occur before an organization is created; their application lineage
// and single-account rules remain the responsibility of the domain command.
public sealed record AccountApprovalRequirement(string ApproverPanel, string? TargetContextType);

public static class AccountApprovalAuthority
{
    public static AccountApprovalRequirement? Resolve(AccountApprovalTarget target) => target switch
    {
        AccountApprovalTarget.CreativeHouseManager => new("moon", "creative_house"),
        AccountApprovalTarget.OrganizationManager => new("moon", "organization"),
        AccountApprovalTarget.CompanyRepresentative => new("moon", null),
        AccountApprovalTarget.StartupRepresentative => new("aineh", null),
        AccountApprovalTarget.InternalMoonUser => new("moon", null),
        AccountApprovalTarget.InternalCreativeHouseUser => new("aineh", "creative_house"),
        AccountApprovalTarget.InternalOrganizationUser => new("organization", "organization"),
        _ => null
    };
}

// Manager-only approval admission for subsequent IAM packages. Internal service;
// no HTTP endpoint, provisioning, designation or role grant. Use inside the
// protected command transaction. Reuse the existing lock order, active identity,
// principal acceptance and interruption checks; never infer authority from a
// legacy role alone. The caller must separately validate target identity and
// approval/activation lineage. Legacy admission is unchanged until cutover.
public sealed class AccountApprovalAdmission(MoonDbContext db)
{
    public async Task<ScopedCapabilityResult> AuthorizeAsync(ClaimsPrincipal caller,
        AccountApprovalTarget target, Guid? targetOrganizationId, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null) return new("transaction_required");
        var requirement = AccountApprovalAuthority.Resolve(target);
        if (requirement is null ||
            (requirement.TargetContextType is null && targetOrganizationId is not null) ||
            (requirement.TargetContextType is not null &&
             (targetOrganizationId is null || targetOrganizationId == Guid.Empty)))
            return new("invalid_approval_target");

        var capabilities = new ScopedCapabilityService(db);
        // Startup applications do not yet have a target organization. Resolve
        // the sole Aineh context from persisted data, not a browser-supplied ID.
        if (target == AccountApprovalTarget.StartupRepresentative)
            return new(await capabilities.AuthorizeAinehPrincipalAsync(caller, ct)
                ? "allowed" : "authority_required");

        var scope = requirement.ApproverPanel switch
        {
            "moon" => "moon",
            "aineh" => "aineh",
            "organization" => PrincipalDesignationHistory.OrganizationScope(targetOrganizationId!.Value),
            _ => throw new InvalidOperationException("Unknown approval authority.")
        };
        var authorization = await capabilities.AuthorizeAsync(caller, scope,
            scope == "moon" ? null : targetOrganizationId,
            PrincipalCapabilityBoundary.ManageSubordinateAccess, ct);
        if (!authorization.Allowed) return authorization;

        // Moon approval of managers targets an existing active context. Lock
        // its row only after acquiring the common authority lock above.
        if (requirement.ApproverPanel == "moon" && targetOrganizationId is Guid id)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM moon.organizations WHERE \"Id\"={id} FOR UPDATE", ct);
            if (requirement.TargetContextType == "creative_house")
            {
                if (await db.Organizations.AsNoTracking().CountAsync(x => x.Type == "creative_house", ct) != 1
                    || !await db.Organizations.AsNoTracking().AnyAsync(x =>
                        x.Id == id && x.Type == "creative_house" && x.Status == "active", ct))
                    return new("scope_unavailable");
            }
            else if (!await db.Organizations.AsNoTracking().AnyAsync(x =>
                x.Id == id && (x.Type == "emdad" || x.Type == "supervisor") && x.Status == "active", ct))
                return new("scope_unavailable");
        }
        return authorization;
    }
}
