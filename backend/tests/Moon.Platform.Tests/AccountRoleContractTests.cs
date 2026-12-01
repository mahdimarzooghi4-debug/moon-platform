using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AccountRoleContractTests
{
    [Theory]
    [InlineData(GovernedAccountKind.MoonManager, "system_admin", "moon", true)]
    [InlineData(GovernedAccountKind.CreativeHouseManager, "creative_house_manager", "aineh", true)]
    [InlineData(GovernedAccountKind.OrganizationManager, "organization_manager", "organization", true)]
    [InlineData(GovernedAccountKind.CompanyRepresentative, "company", "company", false)]
    [InlineData(GovernedAccountKind.StartupRepresentative, "startup", "startup", false)]
    [InlineData(GovernedAccountKind.InternalMoonUser, "moon_internal_user", "moon", false)]
    [InlineData(GovernedAccountKind.InternalCreativeHouseUser, "creative_house_user", "aineh", false)]
    [InlineData(GovernedAccountKind.InternalOrganizationUser, "organization_user", "organization", false)]
    public void RoleDefinitionsSeparateManagersFromInternalAccounts(GovernedAccountKind kind, string code, string panel, bool manager)
    {
        var definition = Assert.IsType<AccountRoleDefinition>(AccountRoleContract.Resolve(kind));
        Assert.Equal(kind, definition.Kind);
        Assert.Equal(code, definition.RoleCode);
        Assert.Equal(panel, definition.Panel);
        Assert.Equal(manager, definition.Manager);
        Assert.True(AccountRoleContract.MatchesBusinessRole(kind, [code, "default-roles-moon", "offline_access"]));
        Assert.False(AccountRoleContract.MatchesBusinessRole(kind, ["default-roles-moon"]));
        foreach (var other in Enum.GetValues<GovernedAccountKind>().Where(x => x != kind))
            Assert.False(AccountRoleContract.MatchesBusinessRole(kind, [code, AccountRoleContract.Resolve(other)!.RoleCode]));
        foreach (var legacy in new[] { SystemRoles.ProductOwner, SystemRoles.Evaluator, SystemRoles.Supervisor, SystemRoles.Finance, SystemRoles.Auditor })
            Assert.False(AccountRoleContract.MatchesBusinessRole(kind, [code, legacy]));
    }

    [Fact]
    public void FutureRolesAreNotLegacyGenericMembershipGrants()
    {
        foreach (var code in new[] { AccountRoleContract.CreativeHouseManager, AccountRoleContract.CreativeHouseUser,
            AccountRoleContract.OrganizationManager, AccountRoleContract.OrganizationUser, AccountRoleContract.MoonInternalUser })
            foreach (var type in new[] { "creative_house", "emdad", "supervisor", "company", "startup" })
                Assert.False(PanelMembershipAdmission.AllowsGenericRoleCode(type, code));
        Assert.Null(AccountRoleContract.Resolve((GovernedAccountKind)0));
        Assert.Null(AccountRoleContract.ResolveApprovalTarget((AccountApprovalTarget)0));
        Assert.Equal(7, Enum.GetValues<AccountApprovalTarget>().Select(x => AccountRoleContract.ResolveApprovalTarget(x)!.RoleCode).Distinct().Count());
        Assert.DoesNotContain(Enum.GetValues<AccountApprovalTarget>(), x => AccountRoleContract.ResolveApprovalTarget(x)!.RoleCode == SystemRoles.SystemAdmin);
        Assert.False(AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.CreativeHouseManager, [SystemRoles.ProductOwner]));
        Assert.False(AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.OrganizationManager, [SystemRoles.Supervisor]));
    }
}
