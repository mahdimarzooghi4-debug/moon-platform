using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalMobileEvidenceTests
{
    [Fact]
    public void ExactFreshSignedSessionEvidenceIsBoundToTargetAndCanonicalMobile()
    {
        const string subject="fixture-user",mobile="09120000100";
        var appointed=DateTimeOffset.FromUnixTimeMilliseconds(1800000000000);
        var consumed=appointed.AddSeconds(1);
        var now=consumed.AddSeconds(1);
        var id=Guid.NewGuid();
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject+"\n"+mobile))).ToLowerInvariant();
        string Proof(DateTimeOffset time)=>$"v1:{time.ToUnixTimeMilliseconds()}:{id:D}:{hash}";
        ClaimsPrincipal Caller(string? proof,string sub=subject,string client="moon-web",bool duplicate=false)
        {
            var claims=new List<Claim>{new("sub",sub),new("azp",client)};
            if(proof is not null)claims.Add(new("moon_sms_proof",proof));
            if(duplicate)claims.Add(new("moon_sms_proof",proof!));
            return new(new ClaimsIdentity(claims,"fixture"));
        }
        Assert.Equal("moon-sms-consumed:"+id.ToString("D"),PrincipalMobileEvidence.Verify(Caller(Proof(consumed)),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(null),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(appointed)),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(now.AddMilliseconds(1))),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(consumed)),subject,"09120000101",appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(consumed),sub:"different"),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(consumed),client:"other-client"),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(Caller(Proof(consumed),duplicate:true),subject,mobile,appointed,now));
        Assert.Null(PrincipalMobileEvidence.Verify(new ClaimsPrincipal(new ClaimsIdentity()),subject,mobile,appointed,now));
    }
}
