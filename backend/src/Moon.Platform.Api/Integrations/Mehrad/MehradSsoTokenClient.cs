using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace Moon.Platform.Api.Integrations.Mehrad;

/// <summary>
/// Server-only implementation of the documented Mehrad authorization-code exchange.
/// This client does not authenticate a Moon user or create a session.
/// </summary>
public sealed class MehradSsoTokenClient(HttpClient httpClient)
{
    public static string CreateClientSignature(string clientSecret, string authorizationCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationCode);
        var digest = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(clientSecret),
            Encoding.UTF8.GetBytes(authorizationCode));
        return Convert.ToHexStringLower(digest);
    }

    public async Task<MehradTokenResponse> ExchangeCodeAsync(
        Guid merchantId,
        string clientSecret,
        string authorizationCode,
        MehradProviderEndpoints provider,
        CancellationToken cancellationToken = default)
    {
        if (merchantId == Guid.Empty) throw new ArgumentException("Merchant ID is required.", nameof(merchantId));
        ArgumentNullException.ThrowIfNull(provider);
        var signature = CreateClientSignature(clientSecret, authorizationCode);
        using var response = await httpClient.PostAsJsonAsync(
            provider.TokenUrl,
            new
            {
                grant_type = "authorization_code",
                merchant_id = merchantId,
                code = authorizationCode,
                client_signature = signature
            },
            cancellationToken);

        await MehradProviderFailure.EnsureSuccessAsync(response, cancellationToken);
        MehradTokenResponse? token;
        try
        {
            token = await response.Content.ReadFromJsonAsync<MehradTokenResponse>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);
        }
        if (token is null)
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);

        // Start the local lease only after the provider response has been received.
        token = token with { ReceivedAtUtc = DateTimeOffset.UtcNow };
        if (string.IsNullOrWhiteSpace(token.AccessToken) ||
            !string.Equals(token.TokenType, "Bearer", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(token.Scope) ||
            token.ExpiresIn is <= 0 or > MehradTokenResponse.MaximumAccessTokenLifetimeSeconds)
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);

        return token;
    }
}

public sealed record MehradTokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("scope")] string Scope,
    [property: JsonPropertyName("id_token")] string? IdToken)
{
    // The documented Mehrad Access Token lifetime is 12 hours. Shorter
    // provider-issued lifetimes are accepted; longer ones fail closed.
    public const int MaximumAccessTokenLifetimeSeconds = 12 * 60 * 60;

    [JsonIgnore]
    public DateTimeOffset ReceivedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public DateTimeOffset ExpiresAtUtc => ReceivedAtUtc.AddSeconds(ExpiresIn);

    public void EnsureAccessTokenUsable(DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(AccessToken) ||
            !string.Equals(TokenType, "Bearer", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(Scope) ||
            ExpiresIn is <= 0 or > MaximumAccessTokenLifetimeSeconds ||
            ReceivedAtUtc > now.AddMinutes(1))
            throw new SecurityTokenException("Invalid Mehrad Access Token lease.");

        if (ExpiresAtUtc <= now)
            throw new SecurityTokenExpiredException("Mehrad Access Token is expired.");
    }

    public void EnsureAccessTokenUsable() => EnsureAccessTokenUsable(DateTimeOffset.UtcNow);
}
