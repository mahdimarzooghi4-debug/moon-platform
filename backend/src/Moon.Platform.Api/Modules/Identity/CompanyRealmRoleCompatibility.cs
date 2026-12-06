using System.Security.Claims;
using System.Text.Json;

namespace Moon.Platform.Api.Modules.Identity;

// Keycloak's standard realm_access.roles is a signed access-token claim,
// equivalent in provenance to the custom flat realm-role mapper. Normalize
// only the company role, after JWT validation and the session fence. Never
// derive a token role from memberships, client roles, or a request parameter.
public static class CompanyRealmRoleCompatibility
{
    public static void NormalizeValidatedPrincipal(ClaimsPrincipal caller)
    {
        if (caller.Identity is not ClaimsIdentity identity || !identity.IsAuthenticated
            || caller.Identities.Count() != 1
            || caller.HasClaim("roles", SystemRoles.Company)) return;
        var subjects = caller.FindAll("sub").ToArray();
        var clients = caller.FindAll("azp").ToArray();
        var realm = caller.FindAll("realm_access").ToArray();
        if (subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0].Value)
            || clients.Length != 1 || clients[0].Value != "moon-web"
            || realm.Length != 1 || realm[0].Value.Length > 16384) return;
        try
        {
            using var document = JsonDocument.Parse(realm[0].Value);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return;
            var roleFields = document.RootElement.EnumerateObject().Where(x => x.NameEquals("roles")).ToArray();
            if (roleFields.Length != 1 || roleFields[0].Value.ValueKind != JsonValueKind.Array) return;
            var roleValues = roleFields[0].Value.EnumerateArray().ToArray();
            if (roleValues.Any(x => x.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(x.GetString()))) return;
            var roles = roleValues.Select(x => x.GetString()!).ToArray();
            if (roles.Count(x => x == SystemRoles.Company) != 1
                || roles.Distinct(StringComparer.Ordinal).Count() != roles.Length) return;
            var combined = roles.Concat(caller.FindAll("roles").Select(x => x.Value));
            if (!AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.CompanyRepresentative, combined)) return;
            identity.AddClaim(new Claim("roles", SystemRoles.Company, ClaimValueTypes.String,
                realm[0].Issuer, realm[0].OriginalIssuer));
        }
        catch (JsonException)
        {
            // Malformed alternate claims must not grant access.
        }
    }
}
