using System.Net;
using System.Text.Json;

namespace Moon.Platform.Api.Integrations.Mehrad;

public enum MehradFailureKind
{
    InvalidGrant, UnauthorizedClient, Validation, UnsupportedGrant,
    InvalidRequest, InvalidResponse, Upstream
}

/// <summary>Sanitized provider failure. Never retain the remote message or body.</summary>
public sealed class MehradProviderFailure(MehradFailureKind kind, HttpStatusCode status)
    : HttpRequestException("Mehrad provider request failed.", null, status)
{
    public MehradFailureKind Kind { get; } = kind;

    public static async Task EnsureSuccessAsync(HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        if (response.IsSuccessStatusCode) return;

        string? code = null;
        try
        {
            // Bound the amount parsed even if the provider returns an unexpected error body.
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[8193];
            var count = await stream.ReadAtLeastAsync(buffer, buffer.Length,
                throwIfEndOfStream: false, cancellationToken: cancellationToken);
            if (count <= 8192)
            {
                using var json = JsonDocument.Parse(buffer.AsMemory(0, count));
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("success", out var success) &&
                    success.ValueKind == JsonValueKind.False &&
                    root.TryGetProperty("error", out var error) &&
                    error.ValueKind == JsonValueKind.Object &&
                    error.TryGetProperty("code", out var value) &&
                    value.ValueKind == JsonValueKind.String)
                    code = value.GetString();
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        var kind = ((int)response.StatusCode, code) switch
        {
            (400, "SSO_INVALID_GRANT") => MehradFailureKind.InvalidGrant,
            (401, "SSO_UNAUTHORIZED_CLIENT") => MehradFailureKind.UnauthorizedClient,
            (422, "VALIDATION_ERROR") => MehradFailureKind.Validation,
            (400, "SSO_UNSUPPORTED_GRANT_TYPE") => MehradFailureKind.UnsupportedGrant,
            (400, "SSO_INVALID_REQUEST") => MehradFailureKind.InvalidRequest,
            _ => MehradFailureKind.Upstream
        };
        throw new MehradProviderFailure(kind, response.StatusCode);
    }
}
