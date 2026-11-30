using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// Application-side invalidation of previously authenticated bearer sessions.
// REVOKED is already committed atomically with the principal transition.
// No mutable logout flag, no trust in refresh-issued iat, and no deletion of
// historical grants. Keycloak-side session termination is a separate operation.
public static class PrincipalSessionFence
{
    private static string? SingleClaim(ClaimsPrincipal caller,string name)
    {
        var values=caller.FindAll(name).Select(x=>x.Value).ToArray();
        return values.Length==1&&!string.IsNullOrWhiteSpace(values[0])?values[0]:null;
    }

    public static async Task<bool> AllowsAsync(MoonDbContext db,ClaimsPrincipal caller,DateTimeOffset now,CancellationToken ct)
    {
        if(caller.Identity?.IsAuthenticated!=true||SingleClaim(caller,"sub") is not string subject)return false;
        var latest=await (from e in db.PrincipalDesignationEvents.AsNoTracking()
            join u in db.Users.AsNoTracking() on e.TargetUserId equals u.Id
            where u.ExternalSubject==subject&&e.TargetSubject==subject&&e.Kind==PrincipalDesignationKinds.Revoked
            select (DateTimeOffset?)e.OccurredAtUtc).MaxAsync(ct);
        if(latest is null)return true;
        return FreshOtpAfterRevocation(caller,latest.Value,now);
    }

    // The claim is consumed only from a cryptographically validated JWT.
    // Do not infer authentication time from iat or from session refresh.
    public static bool FreshOtpAfterRevocation(ClaimsPrincipal caller,DateTimeOffset revokedAt,DateTimeOffset now)
    {
        if(caller.Identity?.IsAuthenticated!=true||SingleClaim(caller,"sub") is null
            ||SingleClaim(caller,"azp")!="moon-web"||revokedAt==default||now<revokedAt)return false;
        var proof=SingleClaim(caller,"moon_sms_proof");
        if(proof is null||proof.Length>150)return false;
        var parts=proof.Split(':');
        if(parts.Length!=4||parts[0]!="v1"
            ||!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var millis)
            ||!Guid.TryParseExact(parts[2],"D",out var challenge)||challenge==Guid.Empty
            ||parts[3].Length!=64||!parts[3].All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'))return false;
        DateTimeOffset consumed;
        try{consumed=DateTimeOffset.FromUnixTimeMilliseconds(millis);}
        catch(ArgumentOutOfRangeException){return false;}
        // Strictly after the persisted revocation; same millisecond is denied.
        return consumed>revokedAt&&consumed<=now;
    }
}
