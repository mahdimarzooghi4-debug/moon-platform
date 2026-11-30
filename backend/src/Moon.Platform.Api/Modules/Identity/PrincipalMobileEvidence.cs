using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Moon.Platform.Api.Modules.Identity;

// Pure technical verifier. Only call with a bearer principal already validated
// by the existing JWT middleware and an authoritative current Keycloak username.
// This is not an endpoint, a principal grant or an owner decision.
public static class PrincipalMobileEvidence
{
    public static string? Verify(ClaimsPrincipal caller,string expectedSubject,string currentCanonicalMobile,
        DateTimeOffset appointedAt,DateTimeOffset now)
    {
        if(caller.Identity?.IsAuthenticated!=true||string.IsNullOrWhiteSpace(expectedSubject)
            ||KeycloakAccountClient.NormalizeMobile(currentCanonicalMobile) is null
            ||appointedAt==default||now<appointedAt)return null;
        string? ExactlyOne(string name)
        {
            var claims=caller.FindAll(name).Select(x=>x.Value).ToArray();
            return claims.Length==1?claims[0]:null;
        }
        if(ExactlyOne("sub")!=expectedSubject||ExactlyOne("azp")!="moon-web")return null;
        var proof=ExactlyOne("moon_sms_proof");
        if(proof is null||proof.Length>150)return null;
        var parts=proof.Split(':');
        if(parts.Length!=4||parts[0]!="v1"
            ||!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var millis)
            ||!Guid.TryParseExact(parts[2],"D",out var challenge)||challenge==Guid.Empty
            ||parts[3].Length!=64)return null;
        DateTimeOffset consumed;
        try{consumed=DateTimeOffset.FromUnixTimeMilliseconds(millis);}
        catch(ArgumentOutOfRangeException){return null;}
        if(consumed<=appointedAt||consumed>now)return null;
        var expected=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expectedSubject+"\n"+currentCanonicalMobile))).ToLowerInvariant();
        if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected),Encoding.ASCII.GetBytes(parts[3])))return null;
        return "moon-sms-consumed:"+challenge.ToString("D");
    }
}
