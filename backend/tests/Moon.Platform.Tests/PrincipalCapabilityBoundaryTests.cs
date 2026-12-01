using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalCapabilityBoundaryTests
{
    [Theory]
    [InlineData("moon","organization.register")]
    [InlineData("aineh","project.approve_assign")]
    [InlineData("aineh","project.start.authorize")]
    [InlineData("organization","finance.receipt.verify")]
    public void ApprovedOperationsHaveScopedClassification(string panel,string operation) =>
        Assert.True(PrincipalCapabilityBoundary.IsDelegable(panel,operation));

    [Theory]
    [InlineData("moon","project.approve_assign")]
    [InlineData("organization","project.stop")]
    [InlineData("aineh","identity.principal.appoint")]
    [InlineData("moon","identity.subordinate_access.manage")]
    [InlineData("organization","tax.certificate.issue")]
    [InlineData("startup","project.approve_assign")]
    [InlineData("company","finance.receipt.verify")]
    [InlineData("aineh","unknown")]
    public void UnmappedAndNondelegableOperationsFailClosed(string panel,string operation) =>
        Assert.False(PrincipalCapabilityBoundary.IsDelegable(panel,operation));
}
