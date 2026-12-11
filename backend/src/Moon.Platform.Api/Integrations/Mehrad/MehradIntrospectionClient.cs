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

    public Task<MehradActiveToken?> InspectAsync(
        string accessToken, Guid merchantId, Guid expectedSubject,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        if (expectedSubject == Guid.Empty)
            throw new ArgumentException("Expected subject is required.");
        return InspectCoreAsync(accessToken, merchantId, expectedSubject, provider, cancellationToken);
    }

    // Public catalog admission only. No expected browser identity exists;
    // never expose or reuse the returned provider subject as a login proof.
    public async Task<bool> IsActiveForPublicCatalogAsync(
        MehradTokenResponse exchange, Guid merchantId,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        return await InspectPublicCatalogStatusAsync(exchange, merchantId, provider, cancellationToken) is not null;
    }

    // Only for server-side scoped profile inspection. This status is not a
    // browser identity or a proof of mobile ownership.
    internal async Task<MehradActiveToken?> InspectPublicCatalogStatusAsync(
        MehradTokenResponse exchange, Guid merchantId,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        exchange.EnsureAccessTokenUsable();
        var status = await InspectCoreAsync(exchange.AccessToken, merchantId, null, provider, cancellationToken);
        if (status is null) return null;
        exchange.EnsureAccessTokenUsable();
        return status.ExpiresAtUtc > DateTimeOffset.UtcNow &&
            status.Scopes.ToHashSet(StringComparer.Ordinal).SetEquals(
                exchange.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries)) ? status : null;
    }

    private async Task<MehradActiveToken?> InspectCoreAsync(
        string accessToken, Guid merchantId, Guid? expectedSubject,
        MehradProviderEndpoints provider, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(provider);
        if (merchantId == Guid.Empty)
            throw new ArgumentException("Expected merchant is required.");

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
            result.Subject is null || result.Subject == Guid.Empty ||
            (expectedSubject.HasValue && result.Subject != expectedSubject) || result.ServiceId is null ||
            result.ServiceId == Guid.Empty || string.IsNullOrWhiteSpace(result.Scope) ||
            result.IssuedAt is null || result.ExpiresAt is null ||
            result.IssuedAt <= 0 || result.IssuedAt > now ||
            result.ExpiresAt <= now || result.IssuedAt >= result.ExpiresAt ||
            result.ExpiresAt > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            throw new SecurityTokenException("Invalid Mehrad token status.");

        return new MehradActiveToken(merchantId, result.Subject.Value, result.ServiceId.Value,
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
