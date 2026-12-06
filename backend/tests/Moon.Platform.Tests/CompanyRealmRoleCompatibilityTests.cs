using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class CompanyRealmRoleCompatibilityTests
{
    private static ClaimsPrincipal Caller(string realm, string client = "moon-web", params string[] flat)
        => new(new ClaimsIdentity(new[] { new Claim("sub", "fixture"), new Claim("azp", client),
            new Claim("realm_access", realm) }.Concat(flat.Select(x => new Claim("roles", x))), "fixture", "sub", "roles"));

    [Fact]
    public async Task ValidatedSignedKeycloakStandardRealmClaimNormalizesOnlyCompany()
    {
        var key = new SymmetricSecurityKey(new byte[32]);
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://issuer.example/realms/moon",
            Audience = "moon-api",
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object> { ["sub"] = "fixture", ["azp"] = "moon-web",
                ["realm_access"] = JsonSerializer.SerializeToElement(new { roles = new[] { "company", "offline_access" } }) }
        });
        var validated = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = "https://issuer.example/realms/moon", ValidAudience = "moon-api",
            IssuerSigningKey = key, ValidateIssuerSigningKey = true, ValidateLifetime = true,
            RoleClaimType = "roles", AuthenticationType = "fixture"
        });
        Assert.True(validated.IsValid, validated.Exception?.Message);
        var caller = new ClaimsPrincipal(validated.ClaimsIdentity);
        Assert.False(caller.HasClaim("roles", "company"));
        CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(caller);
        CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(caller);
        Assert.Single(caller.FindAll("roles"));
        Assert.True(caller.IsInRole("company"));
        Assert.False(caller.HasClaim("roles", "offline_access"));
    }

    [Theory]
    [InlineData("{\"roles\":[\"startup\"]}")]
    [InlineData("{\"roles\":[\"company\",\"system_admin\"]}")]
    [InlineData("{\"roles\":[\"company\",\"startup\"]}")]
    [InlineData("{\"roles\":[\"company\",\"auditor\"]}")]
    [InlineData("{\"roles\":[\"Company\"]}")]
    [InlineData("{\"roles\":[\"company\",\"company\"]}")]
    [InlineData("{\"roles\":[\"company\",42]}")]
    [InlineData("{\"roles\":\"company\"}")]
    [InlineData("{\"roles\":[\"company\"],\"roles\":[\"company\"]}")]
    [InlineData("invalid")]
    public void MissingMalformedOrConflictingRealmClaimCannotGrantCompany(string realm)
    {
        var caller = Caller(realm);
        CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(caller);
        Assert.False(caller.HasClaim("roles", "company"));
    }

    [Fact]
    public void OtherClientDuplicateClaimsAndConflictingFlatRoleCannotGrantCompany()
    {
        const string realm = "{\"roles\":[\"company\"]}";
        var otherClient = Caller(realm, "other-client");
        var conflicting = Caller(realm, "moon-web", "system_admin");
        var duplicate = Caller(realm);
        ((ClaimsIdentity)duplicate.Identity!).AddClaim(new Claim("realm_access", realm));
        var resourceOnly = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "fixture"), new Claim("azp", "moon-web"),
             new Claim("resource_access", "{\"moon-web\":{\"roles\":[\"company\"]}}")], "fixture"));
        foreach (var caller in new[] { otherClient, conflicting, duplicate, resourceOnly, new ClaimsPrincipal(new ClaimsIdentity()) })
        {
            CompanyRealmRoleCompatibility.NormalizeValidatedPrincipal(caller);
            Assert.False(caller.HasClaim("roles", "company"));
        }
    }
}
