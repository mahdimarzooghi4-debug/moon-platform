using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class MoonOwnerPrivateCommandTests
{
    private static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    [Fact]
    public async Task OperatorFailsClosedBeforeReadingInputOrAccessingRuntimeWhenDisabled()
    {
        using var output=new StringWriter();
        var config=new ConfigurationBuilder().Build();
        var result=await MoonOwnerPrivateCommand.RunAsync(null!,null!,config,
            new StringReader("private-test-input"),output,TimeProvider.System,default);
        Assert.Equal(1,result);
        Assert.Contains("operator_not_configured",output.ToString());
        Assert.DoesNotContain("private-test-input",output.ToString());
    }
    [Fact]
    public async Task UnsignedOrMalformedEnvelopeNeverAccessesRuntime()
    {
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["MoonOwnerPrincipal:OperatorEnabled"]="true",
            ["MoonOwnerPrincipal:BindingKeyBase64"]=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["MoonOwnerPrincipal:OwnerSubject"]="fixture-owner",
            ["MoonOwnerPrincipal:InstallationAudience"]="fixture-installation",
            ["MoonOwnerPrincipal:OwnerPublicKeySpkiBase64"]=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())
        }).Build();
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var d=new MoonSignedOwnerDecision(Guid.NewGuid(),"fixture-owner","fixture-installation","APPOINT",
            Guid.NewGuid(),0,Guid.NewGuid(),"09120000100",now-1,now+60,"");
        async Task Check(string raw,string expected)
        {
            using var output=new StringWriter();
            var result=await MoonOwnerPrivateCommand.RunAsync(null!,null!,configuration,
                new StringReader(raw),output,TimeProvider.System,default);
            Assert.Equal(1,result);Assert.Contains(expected,output.ToString());
            Assert.DoesNotContain(d.DesignatedMobile,output.ToString());
        }
        var json=JsonSerializer.Serialize(d,Json);
        await Check(json,"authority_not_verified");
        await Check(json[..^1]+",\"decisionId\":\""+d.DecisionId+"\"}","invalid_decision");
        await Check(json[..^1]+",\"extra\":true}","invalid_decision");
        await Check(new string('x',8193),"invalid_decision");
        await Check("{}","invalid_decision");
    }
}
