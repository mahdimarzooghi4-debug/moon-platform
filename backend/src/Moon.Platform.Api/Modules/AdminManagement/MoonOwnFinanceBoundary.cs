namespace Moon.Platform.Api.Modules.AdminManagement;

// DEC-0003 classification only. Never evidence, a permission, an accounting
// posting, an investment decision, or a basis for automatically moving money.
public enum MoonOwnFinanceDomain
{
    Unknown = 0,
    MoonRevenue,
    FundHistory,
    ProjectParticipation
}

public static class MoonOwnFinanceBoundary
{
    public static MoonOwnFinanceDomain Classify(string? category) => category switch
    {
        "MOON_REVENUE_EMDAD" or "MOON_REVENUE_STARTUP" or "MOON_REVENUE_FROM_FUND"
            => MoonOwnFinanceDomain.MoonRevenue,
        "FUND_CAPITAL_FROM_MOON" or "FUND_INVESTMENT" or "FUND_PRINCIPAL_RETURN" or "FUND_INCOME"
            => MoonOwnFinanceDomain.FundHistory,
        "PROJECT_PARTICIPATION" => MoonOwnFinanceDomain.ProjectParticipation,
        _ => MoonOwnFinanceDomain.Unknown
    };
}
