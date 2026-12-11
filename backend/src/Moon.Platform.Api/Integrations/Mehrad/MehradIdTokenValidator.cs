using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Moon.Platform.Api.Integrations.Mehrad;

/// <summary>
/// Verifies Mehrad identity claims independently of Moon's Keycloak authentication.
/// This validator never creates a Moon session or grants Moon roles.
/// </summary>
public sealed class MehradIdTokenValidator(HttpClient httpClient)
{

    public async Task<MehradVerifiedIdentity> ValidateAsync(
        MehradTokenResponse exchange,
        Guid merchantId,
        MehradProviderEndpoints provider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        ArgumentNullException.ThrowIfNull(provider);
        if (merchantId == Guid.Empty)
            throw new ArgumentException("Mehrad merchant ID must be configured.", nameof(merchantId));

        // Access tokens do not establish identity. Require the explicitly granted openid scope.
        if (string.IsNullOrWhiteSpace(exchange.Scope) ||
            !exchange.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains("openid", StringComparer.Ordinal))
            throw new MehradIdentityValidationException(MehradIdentityFailure.MissingOpenidScope);
        if (string.IsNullOrWhiteSpace(exchange.IdToken))
            throw new MehradIdentityValidationException(MehradIdentityFailure.MissingIdToken);

        // Provider URL is pinned: never accept a JWKS URL from a request or token.
        using var response = await httpClient.GetAsync(provider.JwksUrl, cancellationToken);
        response.EnsureSuccessStatusCode();
        var signingKeys = new JsonWebKeySet(
            await response.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys();
        if (signingKeys.Count == 0)
            throw new MehradIdentityValidationException(MehradIdentityFailure.NoSigningKeys);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = provider.ExpectedIssuer,
            ValidateAudience = true,
            ValidAudience = merchantId.ToString("D"),
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        };

        ClaimsPrincipal principal = handler.ValidateToken(exchange.IdToken, parameters, out var token);
        if (token is not JwtSecurityToken jwt ||
            jwt.Header.Alg != SecurityAlgorithms.RsaSha256)
            throw new MehradIdentityValidationException(MehradIdentityFailure.Algorithm);

        // The documented audience is the exact merchant ID, not a set of
        // alternative recipients or a URI with a normalized trailing slash.
        if (!jwt.Audiences.SequenceEqual([merchantId.ToString("D")], StringComparer.Ordinal))
            throw new MehradIdentityValidationException(MehradIdentityFailure.Audience);

        var now = DateTime.UtcNow;
        // An expired provider identity must not be used, even within the
        // framework's clock-skew allowance for JWT processing.
        if (jwt.ValidTo <= now)
            throw new SecurityTokenExpiredException("Mehrad ID Token is expired.");
        if (jwt.IssuedAt == DateTime.MinValue ||
            jwt.IssuedAt > now.AddMinutes(1) ||
            jwt.IssuedAt >= jwt.ValidTo)
            throw new MehradIdentityValidationException(MehradIdentityFailure.IssuedAt);

        if (principal.FindFirst("token_type")?.Value != "sso_id")
            throw new MehradIdentityValidationException(MehradIdentityFailure.TokenType);

        var subject = principal.FindFirst("sub")?.Value;
        if (!Guid.TryParse(subject, out var userId) || userId == Guid.Empty)
            throw new MehradIdentityValidationException(MehradIdentityFailure.Subject);

        // Provider identity is data, not a Moon JWT/ClaimsPrincipal.
        return new MehradVerifiedIdentity(
            userId.ToString("D"),
            principal.FindFirst("name")?.Value,
            new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero));
    }
}

public sealed record MehradVerifiedIdentity(
    string MehradSubject, string? Name, DateTimeOffset TokenExpiresAtUtc);


// Fixed categories only. Never include a JWT, claim value, key id,
// exception message or upstream response in diagnostic output.
public enum MehradIdentityFailure
{
    MissingOpenidScope, MissingIdToken, NoSigningKeys, Algorithm, Audience,
    IssuedAt, TokenType, Subject
}

public sealed class MehradIdentityValidationException(MehradIdentityFailure failure)
    : SecurityTokenException("Mehrad identity validation failed.")
{
    public MehradIdentityFailure Failure { get; } = failure;
}

public static class MehradIdentityDiagnostics
{
    public static string Classify(SecurityTokenException exception) => exception switch
    {
        MehradIdentityValidationException { Failure: MehradIdentityFailure.MissingOpenidScope } => "missing_openid_scope",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.MissingIdToken } => "missing_id_token",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.NoSigningKeys } => "no_signing_keys",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.Algorithm } => "invalid_algorithm",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.Audience } => "invalid_audience",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.IssuedAt } => "invalid_issued_at",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.TokenType } => "invalid_token_type",
        MehradIdentityValidationException { Failure: MehradIdentityFailure.Subject } => "invalid_subject",
        SecurityTokenInvalidIssuerException => "invalid_issuer",
        SecurityTokenInvalidAudienceException => "invalid_audience",
        SecurityTokenSignatureKeyNotFoundException => "signing_key_not_found",
        SecurityTokenInvalidSignatureException => "invalid_signature",
        SecurityTokenInvalidAlgorithmException => "invalid_algorithm",
        SecurityTokenExpiredException => "expired_token",
        SecurityTokenNotYetValidException => "not_yet_valid",
        SecurityTokenNoExpirationException => "missing_expiration",
        SecurityTokenInvalidLifetimeException => "invalid_lifetime",
        _ => "identity_validation_failed"
    };
}
