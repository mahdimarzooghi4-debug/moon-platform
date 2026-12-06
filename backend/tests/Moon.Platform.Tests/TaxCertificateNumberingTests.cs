using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class TaxCertificateNumberingTests
{
    [Fact]
    public void MissingAuthorityFailsClosed()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TaxCertificates:AutomaticLetterNumberingEnabled"] = "true",
            ["TaxCertificates:AutomaticLetterNumberPrefix"] = "TEST",
            ["TaxCertificates:AutomaticLetterNumberStart"] = "7",
        }).Build();
        Assert.Null(TaxCertificateNumbering.FromConfiguration(config, Guid.NewGuid()));
    }

    [Fact]
    public void NumberingConfigurationIsScopedToTheAuthorizedOrganization()
    {
        var organization = Guid.NewGuid();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TaxCertificates:AutomaticLetterNumberingEnabled"] = "true",
            ["TaxCertificates:AutomaticLetterNumberOrganizationId"] = organization.ToString("D"),
            ["TaxCertificates:AutomaticLetterNumberPrefix"] = "TEST",
            ["TaxCertificates:AutomaticLetterNumberStart"] = "7",
            ["TaxCertificates:AutomaticLetterNumberAuthorizationReference"] = "fixture-only",
        }).Build();
        Assert.Null(TaxCertificateNumbering.FromConfiguration(config, Guid.NewGuid()));
        Assert.Equal(new TaxCertificateNumberingPolicy("TEST", 7, "fixture-only"),
            TaxCertificateNumbering.FromConfiguration(config, organization));
    }

    [Fact]
    public void UsesApprovedStartAndDoesNotReusePriorSerials()
    {
        var policy = new TaxCertificateNumberingPolicy("TEST", 7, "fixture-only");
        Assert.Equal("TEST-00000007", TaxCertificateNumbering.Next(policy, []));
        Assert.Equal("TEST-00000011", TaxCertificateNumbering.Next(policy,
            ["TEST-00000010", "TEST-00000008", "OTHER-00000099"]));
        Assert.Null(TaxCertificateNumbering.Next(policy, ["TEST-9223372036854775807"]));
    }
}
