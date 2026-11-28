using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectPlanFingerprintTests
{
    [Fact]
    public void FingerprintBindsExactContentIdentityAndArrayOrder()
    {
        var project=Guid.NewGuid();var id=Guid.NewGuid();
        ProjectVersion V(string json, long amount=1000, Guid? versionId=null)=>new()
        {
            Id=versionId??id,ProjectId=project,VersionNumber=1,Title="Project",Description="Plan",
            ProposalDataJson=json,FundingTargetMinor=amount,FundingTargetCurrency="IRR"
        };
        var expected=ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}"));
        Assert.Equal(expected,ProjectPlanFingerprint.Compute(V("{ \"b\":{\"y\":null,\"x\":true}, \"a\":[1,2]}")));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[2,1],\"b\":{\"x\":true,\"y\":null}}")));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}",1001)));
        Assert.NotEqual(expected,ProjectPlanFingerprint.Compute(V("{\"a\":[1,2],\"b\":{\"x\":true,\"y\":null}}",versionId:Guid.NewGuid())));
    }
}
