using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace Moon.Platform.Api.Integrations.Mehrad;

/// <summary>Internal token-status check only, not a login or browser-binding proof.</summary>
public sealed class MehradIntrospectionClient(HttpClient httpClient)
{
    public Task<MehradActiveToken?> InspectAsync(
        MehradTokenResponse exchange, Guid merchantId, Guid expectedSubject,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        exchange.EnsureAccessTokenUsable();
        return InspectAsync(exchange.AccessToken, merchantId, expectedSubject, provider, cancellationToken);
    }

    public async Task<MehradActiveToken?> InspectAsync(
        string accessToken, Guid merchantId, Guid expectedSubject,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(provider);
        if (merchantId == Guid.Empty || expectedSubject == Guid.Empty)
            throw new ArgumentException("Expected merchant and subject are required.");

        using var response = await httpClient.PostAsJsonAsync(provider.IntrospectionUrl,
            new { token = accessToken, merchant_id = merchantId }, cancellationToken);
        await MehradProviderFailure.EnsureSuccessAsync(response, cancellationToken);

        IntrospectionResponse? result;
        try
        {
            result = await response.Content.ReadFromJsonAsync<IntrospectionResponse>(cancellationToken);
        }
        catch (JsonException)
        {
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);
        }

        if (result?.Active == false) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (result?.Active != true || result.MerchantId != merchantId ||
            result.Subject != expectedSubject || result.ServiceId is null ||
            result.ServiceId == Guid.Empty || string.IsNullOrWhiteSpace(result.Scope) ||
            result.IssuedAt is null || result.ExpiresAt is null ||
            result.IssuedAt <= 0 || result.IssuedAt > now ||
            result.ExpiresAt <= now || result.IssuedAt >= result.ExpiresAt ||
            result.ExpiresAt > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            throw new SecurityTokenException("Invalid Mehrad token status.");

        return new MehradActiveToken(merchantId, expectedSubject, result.ServiceId.Value,
            result.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            DateTimeOffset.FromUnixTimeSeconds(result.ExpiresAt.Value));
    }

    private sealed record IntrospectionResponse(
        [property: JsonPropertyName("active")] bool? Active,
        [property: JsonPropertyName("merchant_id")] Guid? MerchantId,
        [property: JsonPropertyName("service_id")] Guid? ServiceId,
        [property: JsonPropertyName("sub")] Guid? Subject,
        [property: JsonPropertyName("scope")] string? Scope,
        [property: JsonPropertyName("iat")] long? IssuedAt,
        [property: JsonPropertyName("exp")] long? ExpiresAt);
}

public sealed record MehradActiveToken(Guid MerchantId, Guid Subject, Guid ServiceId,
    IReadOnlyList<string> Scopes, DateTimeOffset ExpiresAtUtc);
