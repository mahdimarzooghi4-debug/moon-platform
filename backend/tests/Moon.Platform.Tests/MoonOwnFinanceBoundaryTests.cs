using Moon.Platform.Api.Modules.AdminManagement;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MoonOwnFinanceBoundaryTests
{
    [Theory]
    [InlineData("MOON_REVENUE_EMDAD", MoonOwnFinanceDomain.MoonRevenue)]
    [InlineData("MOON_REVENUE_STARTUP", MoonOwnFinanceDomain.MoonRevenue)]
    [InlineData("MOON_REVENUE_FROM_FUND", MoonOwnFinanceDomain.MoonRevenue)]
    [InlineData("FUND_CAPITAL_FROM_MOON", MoonOwnFinanceDomain.FundHistory)]
    [InlineData("FUND_INVESTMENT", MoonOwnFinanceDomain.FundHistory)]
    [InlineData("FUND_PRINCIPAL_RETURN", MoonOwnFinanceDomain.FundHistory)]
    [InlineData("FUND_INCOME", MoonOwnFinanceDomain.FundHistory)]
    [InlineData("PROJECT_PARTICIPATION", MoonOwnFinanceDomain.ProjectParticipation)]
    public void ApprovedCategoriesStayInTheirOwnDomain(string category, MoonOwnFinanceDomain expected)
        => Assert.Equal(expected, MoonOwnFinanceBoundary.Classify(category));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("fund_income")]
    [InlineData(" FUND_INCOME")]
    [InlineData("FUND_CAPITAL_FROM_COMPANY")]
    [InlineData("FUND_CAPITAL_FROM_EMDAD")]
    [InlineData("AUTOMATIC_STARTUP_FEE")]
    [InlineData("FUND_PROFIT_SHARE_30")]
    [InlineData("WITHDRAWABLE_BALANCE")]
    [InlineData("FUND_PROJECT_PAYMENT_SHORTCUT")]
    public void UnknownOrUnapprovedCategoriesFailClosed(string? category)
        => Assert.Equal(MoonOwnFinanceDomain.Unknown, MoonOwnFinanceBoundary.Classify(category));
}
