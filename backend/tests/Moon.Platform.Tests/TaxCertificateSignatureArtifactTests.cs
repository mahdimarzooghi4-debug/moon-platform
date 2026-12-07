using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class TaxCertificateSignatureArtifactTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-base64")]
    [InlineData("PHN2Zz48L3N2Zz4=")]
    public void RejectsInvalidSignature(string? input) => Assert.Null(TaxCertificateSignatureArtifact.Prepare(input));

    [Fact]
    public void DigestBindsExactBytes() =>
        Assert.NotEqual(TaxCertificateSignatureArtifact.Digest([1, 2]), TaxCertificateSignatureArtifact.Digest([1, 3]));
}
