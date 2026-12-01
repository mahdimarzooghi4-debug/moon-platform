namespace Moon.Platform.Api.Modules.Identity;

// Temporary fail-closed boundary for the existing generic admin workflow.
// Not a principal registry, delegation policy or account replacement contract.
public static class PanelMembershipAdmission
{
    public static bool IsSingleUserType(string type) => type is "company" or "startup";

    public static bool AllowsGenericRoleCode(string type, string roleCode) =>
        (type, roleCode) switch
        {
            ("creative_house", SystemRoles.ProductOwner or SystemRoles.Evaluator) => true,
            ("emdad" or "supervisor", SystemRoles.Supervisor) => true,
            _ => false
        };

    public static bool AllowsGenericGrant(string type, Guid roleId, string roleCode) =>
        AllowsGenericRoleCode(type, roleCode) && roleId == (roleCode switch
        {
            SystemRoles.ProductOwner => SystemRoles.ProductOwnerId,
            SystemRoles.Evaluator => SystemRoles.EvaluatorId,
            SystemRoles.Supervisor => SystemRoles.SupervisorId,
            _ => Guid.Empty
        });
}
