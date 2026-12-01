namespace Moon.Platform.Api.Modules.Identity;

// IAM-01b: technical role vocabulary for the future cutover, not a grant,
// realm mutation, DB seed, or replacement for accepted-manager evidence.
// Retain existing identifiers only when their business meaning is unambiguous.
// Old product_owner/supervisor memberships cannot classify a manager or internal
// user automatically. An explicit, reviewed per-account reconciliation is required.
public enum GovernedAccountKind
{
    MoonManager = 1,
    CreativeHouseManager,
    OrganizationManager,
    CompanyRepresentative,
    StartupRepresentative,
    InternalMoonUser,
    InternalCreativeHouseUser,
    InternalOrganizationUser
}

public sealed record AccountRoleDefinition(GovernedAccountKind Kind, string RoleCode,
    string Panel, string DisplayName, bool Manager);

public static class AccountRoleContract
{
    public const string CreativeHouseManager = "creative_house_manager";
    public const string CreativeHouseUser = "creative_house_user";
    public const string OrganizationManager = "organization_manager";
    public const string OrganizationUser = "organization_user";
    public const string MoonInternalUser = "moon_internal_user";

    public static AccountRoleDefinition? Resolve(GovernedAccountKind kind) => kind switch
    {
        GovernedAccountKind.MoonManager => new(kind, SystemRoles.SystemAdmin, "moon", "مدیر ماه", true),
        GovernedAccountKind.CreativeHouseManager => new(kind, CreativeHouseManager, "aineh", "مدیر خانه خلاق", true),
        GovernedAccountKind.OrganizationManager => new(kind, OrganizationManager, "organization", "مدیر سازمان", true),
        GovernedAccountKind.CompanyRepresentative => new(kind, SystemRoles.Company, "company", "نماینده شرکت", false),
        GovernedAccountKind.StartupRepresentative => new(kind, SystemRoles.Startup, "startup", "نماینده استارتاپ", false),
        GovernedAccountKind.InternalMoonUser => new(kind, MoonInternalUser, "moon", "کاربر داخلی ماه", false),
        GovernedAccountKind.InternalCreativeHouseUser => new(kind, CreativeHouseUser, "aineh", "کاربر داخلی خانه خلاق", false),
        GovernedAccountKind.InternalOrganizationUser => new(kind, OrganizationUser, "organization", "کاربر داخلی سازمان", false),
        _ => null
    };

    // Role assignment and approval must be separate. This mapping may select
    // the required role for a reviewed target but never proves the approval.
    public static AccountRoleDefinition? ResolveApprovalTarget(AccountApprovalTarget target) => target switch
    {
        AccountApprovalTarget.CreativeHouseManager => Resolve(GovernedAccountKind.CreativeHouseManager),
        AccountApprovalTarget.OrganizationManager => Resolve(GovernedAccountKind.OrganizationManager),
        AccountApprovalTarget.CompanyRepresentative => Resolve(GovernedAccountKind.CompanyRepresentative),
        AccountApprovalTarget.StartupRepresentative => Resolve(GovernedAccountKind.StartupRepresentative),
        AccountApprovalTarget.InternalMoonUser => Resolve(GovernedAccountKind.InternalMoonUser),
        AccountApprovalTarget.InternalCreativeHouseUser => Resolve(GovernedAccountKind.InternalCreativeHouseUser),
        AccountApprovalTarget.InternalOrganizationUser => Resolve(GovernedAccountKind.InternalOrganizationUser),
        _ => null
    };

    public static bool IsStagedRole(string roleCode) =>
        roleCode is CreativeHouseManager or CreativeHouseUser or OrganizationManager or OrganizationUser or MoonInternalUser;

    public static bool IsLegacyAmbiguousRole(string roleCode) =>
        roleCode is SystemRoles.ProductOwner or SystemRoles.Supervisor or SystemRoles.Evaluator
            or SystemRoles.Finance or SystemRoles.Auditor;

    // For future exact-account readback: among the known business roles,
    // require exactly the expected role and no legacy/other governed role.
    // Keycloak default roles are not business roles; unknown roles are not
    // considered proof of safe provider permissions and need separate review.
    public static bool MatchesBusinessRole(GovernedAccountKind kind, IEnumerable<string> effectiveRoles)
    {
        var expected = Resolve(kind);
        if (expected is null) return false;
        var roles = effectiveRoles.ToHashSet(StringComparer.Ordinal);
        return roles.Contains(expected.RoleCode)
            && !roles.Any(IsLegacyAmbiguousRole)
            && !Enum.GetValues<GovernedAccountKind>().Any(other =>
                other != kind && roles.Contains(Resolve(other)!.RoleCode));
    }
}
