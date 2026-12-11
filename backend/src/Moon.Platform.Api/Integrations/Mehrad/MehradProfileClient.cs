using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace Moon.Platform.Api.Integrations.Mehrad;

/// <summary>
/// Server-side retrieval of already consented/scoped Mehrad profile information.
/// Profile data is not authentication evidence and must never be used to assign Moon roles.
/// </summary>
public sealed class MehradProfileClient(HttpClient httpClient)
{

    // A least-data projection for a temporary diagnostic. Do not retain or
    // return the actual mobile to the caller/browser. The provider does not
    // establish ownership of this mobile or bind the unsolicited callback.
    public async Task<MehradMobileAvailability> CheckMobileAvailabilityAsync(
        MehradTokenResponse exchange, Guid merchantId, MehradIntrospectionClient introspection,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        return (await ReadMobileCandidateAsync(exchange, merchantId, introspection, provider, cancellationToken)).Availability;
    }

    internal async Task<MehradMobileCandidate> ReadMobileCandidateAsync(
        MehradTokenResponse exchange, Guid merchantId, MehradIntrospectionClient introspection,
        MehradProviderEndpoints provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(introspection);
        var status = await introspection.InspectPublicCatalogStatusAsync(
            exchange, merchantId, provider, cancellationToken);
        if (status is null) return new(MehradMobileAvailability.InvalidAccessStatus, null, default);
        if (!status.Scopes.Contains("profile", StringComparer.Ordinal))
            return new(MehradMobileAvailability.MissingProfileScope, null, default);

        exchange.EnsureAccessTokenUsable();
        using var request = new HttpRequestMessage(HttpMethod.Get, provider.ProfileUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", exchange.AccessToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await MehradProviderFailure.EnsureSuccessAsync(response, cancellationToken);
        MobileProjection? result;
        try
        {
            result = await response.Content.ReadFromJsonAsync<MobileProjection>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);
        }
        exchange.EnsureAccessTokenUsable();
        if (status.ExpiresAtUtc <= DateTimeOffset.UtcNow || result is null ||
            !Guid.TryParse(result.Sub, out var subject) || subject != status.Subject)
            throw new SecurityTokenException("Invalid scoped mobile profile.");

        if (string.IsNullOrWhiteSpace(result.Mobile)) return new(MehradMobileAvailability.MobileMissing, null, default);
        var mobile = result.Mobile;
        var local = mobile.StartsWith("+98", StringComparison.Ordinal) ? "0" + mobile[3..] :
            mobile.StartsWith("0098", StringComparison.Ordinal) ? "0" + mobile[4..] : mobile;
        return local.Length == 11 && local.StartsWith("09", StringComparison.Ordinal) &&
            local.All(c => c is >= '0' and <= '9')
            ? new(MehradMobileAvailability.MobileAvailable, local,
                status.ExpiresAtUtc < exchange.ExpiresAtUtc ? status.ExpiresAtUtc : exchange.ExpiresAtUtc)
            : new(MehradMobileAvailability.MobileInvalidFormat, null, default);
    }

    private sealed record MobileProjection(
        [property: JsonPropertyName("sub")] string? Sub,
        [property: JsonPropertyName("mobile")] string? Mobile);

    public async Task<MehradProfile> FetchProfileAsync(
        MehradTokenResponse exchange,
        MehradVerifiedIdentity verifiedIdentity,
        MehradProviderEndpoints provider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        ArgumentNullException.ThrowIfNull(verifiedIdentity);
        ArgumentNullException.ThrowIfNull(provider);

        exchange.EnsureAccessTokenUsable();
        if (!exchange.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains("profile", StringComparer.Ordinal))
            throw new SecurityTokenException("Mehrad profile scope is required.");

        using var request = new HttpRequestMessage(HttpMethod.Get, provider.ProfileUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", exchange.AccessToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await MehradProviderFailure.EnsureSuccessAsync(response, cancellationToken);
        MehradProfile? profile;
        try
        {
            profile = await response.Content.ReadFromJsonAsync<MehradProfile>(
                cancellationToken: cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new MehradProviderFailure(MehradFailureKind.InvalidResponse, response.StatusCode);
        }

        if (profile is null ||
            !Guid.TryParse(profile.Sub, out var profileSubject) ||
            !Guid.TryParse(verifiedIdentity.MehradSubject, out var verifiedSubject) ||
            profileSubject != verifiedSubject)
            throw new SecurityTokenException("Mehrad profile subject does not match validated identity.");

        // Do not persist fields automatically. The consumer must explicitly choose permitted fields.
        return profile;
    }
}

public sealed record MehradProfile(
    [property: JsonPropertyName("sub")] string Sub,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("first_name")] string? FirstName,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("mobile")] string? Mobile,
    [property: JsonPropertyName("national_code")] string? NationalCode,
    [property: JsonPropertyName("birth_date")] string? BirthDate);

public enum MehradMobileAvailability
{
    InvalidAccessStatus, MissingProfileScope, MobileMissing, MobileInvalidFormat, MobileAvailable
}

internal sealed record MehradMobileCandidate(MehradMobileAvailability Availability, string? Mobile, DateTimeOffset ExpiresAtUtc);
