namespace Moon.Platform.Api.Modules.Identity;

// Technical vocabulary for DEC-0008 decisions 5–6. This is classification only,
// never a grant, legal authority, or a substitute for per-command authorization.
// Unlisted operations fail closed until mapped to their actual domain contract.
public static class PrincipalCapabilityBoundary
{
    public const string ManageSubordinateAccess = "identity.subordinate_access.manage";
    public const string AppointPrincipal = "identity.principal.appoint";
    public const string RevokePrincipal = "identity.principal.revoke";
    public const string ReplacePrincipal = "identity.principal.replace";

    public static bool IsDelegable(string panel, string operation) => (panel, operation) switch
    {
        ("moon", "organization.register" or "organization.account.verify" or "company.activate" or "certificate.issuer.record"
            or "finance.correction.approve" or "finance.settlement.verify"
            or "finance.own.read" or "finance.own.record" or "project.fee.record") => true,
        ("aineh", "startup.approve" or "project.approve_assign" or "project.reject"
            or "project.revise" or "project.reassign" or "project.start.authorize"
            or "project.advance.authorize" or "stage.performance.approve"
            or "stage.report.review" or "project.final_report.approve" or "project.stop") => true,
        ("organization", "organization.account.register" or "finance.receipt.verify"
            or "finance.payout.record" or "finance.correction.request" or "finance.settlement.record") => true,
        _ => false
    };
}
