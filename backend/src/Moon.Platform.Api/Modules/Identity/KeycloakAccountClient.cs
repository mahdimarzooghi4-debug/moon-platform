using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record KeycloakAdminProvisioningAccount(Guid Subject, bool Enabled);

public sealed class KeycloakAccountClient(HttpClient client, IConfiguration configuration)
{
    public async Task<string?> CreateDisabledAsync(
        string username, string firstName, string lastName, string email, string temporaryPassword,
        CancellationToken cancellationToken)
    {
        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, usersUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            username,
            firstName,
            lastName,
            email,
            enabled = false,
            credentials = new[] { new { type = "password", value = temporaryPassword, temporary = true } }
        });
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
            return null;

        response.EnsureSuccessStatusCode();
        var location = response.Headers.Location?.OriginalString.TrimEnd('/');
        var subject = location?.Split('/').Last();
        return Guid.TryParse(subject, out _)
            ? subject
            : throw new InvalidOperationException("Keycloak did not return the new user ID.");
    }

    // A company representative uses the existing SMS login, not a shared
    // administrator-issued password. Do not mark phone ownership in Keycloak
    // through an invented attribute or introduce password authentication.
    public async Task<string?> CreateSmsOnlyDisabledAsync(
        string username, string firstName, string lastName, string email, CancellationToken cancellationToken)
    {
        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, usersUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            username, firstName, lastName, email, enabled = false,
            requiredActions = Array.Empty<string>()
        });
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return null;
        response.EnsureSuccessStatusCode();
        var subject = response.Headers.Location?.OriginalString.TrimEnd('/').Split('/').Last();
        return Guid.TryParseExact(subject, "D", out _)
            ? subject : throw new InvalidOperationException("Keycloak did not return the new user ID.");
    }

    public async Task<string?> CreateSmsOnlyDisabledAsync(
        string username, string firstName, string lastName, string email,
        Guid requestId, string payloadDigest, CancellationToken cancellationToken)
    {
        if (NormalizeMobile(username) != username || requestId == Guid.Empty
            || !System.Text.RegularExpressions.Regex.IsMatch(payloadDigest, @"\A[A-F0-9]{64}\z"))
            return null;
        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, usersUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var attributes = new Dictionary<string, string[]>
        {
            ["moonAdminUserProvisioningRequestId"] = [requestId.ToString("D")],
            ["moonAdminUserProvisioningPayloadDigest"] = [payloadDigest]
        };
        request.Content = JsonContent.Create(new
        {
            username, firstName, lastName, email, enabled = false,
            requiredActions = Array.Empty<string>(), attributes
        });
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return null;
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != System.Net.HttpStatusCode.Created)
            throw new InvalidOperationException("Keycloak did not confirm admin user creation.");
        var subject = response.Headers.Location?.OriginalString.TrimEnd('/').Split('/').Last();
        return Guid.TryParseExact(subject, "D", out var id) && id != Guid.Empty
            ? subject : throw new InvalidOperationException("Keycloak did not return the new user ID.");
    }

    public async Task<KeycloakAdminProvisioningAccount?> FindAdminProvisioningAccountAsync(
        string username, string firstName, string lastName, string email,
        Guid requestId, string payloadDigest, CancellationToken cancellationToken)
    {
        if (NormalizeMobile(username) != username || requestId == Guid.Empty
            || !System.Text.RegularExpressions.Regex.IsMatch(payloadDigest, @"\A[A-F0-9]{64}\z"))
            return null;
        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        async Task<JsonDocument?> Read(string url)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        }
        using var rows = await Read(usersUrl + "?username=" + Uri.EscapeDataString(username) + "&exact=true");
        if (rows is null || rows.RootElement.ValueKind != JsonValueKind.Array
            || rows.RootElement.GetArrayLength() != 1
            || !TryReadAdminProvisioningAccount(rows.RootElement[0], username, firstName, lastName,
                email, requestId, payloadDigest, out var subject, out var enabled))
            return null;
        using var detail = await Read(usersUrl + "/" + subject.ToString("D"));
        if (detail is null || !TryReadAdminProvisioningAccount(detail.RootElement, username, firstName,
            lastName, email, requestId, payloadDigest, out var verifiedSubject, out var verifiedEnabled)
            || verifiedSubject != subject || verifiedEnabled != enabled)
            return null;
        return new KeycloakAdminProvisioningAccount(subject, enabled);
    }

    public async Task<bool> EnableAdminProvisioningAccountAsync(
        string subject, string username, string firstName, string lastName, string email,
        Guid requestId, string payloadDigest, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(subject, "D", out var expectedSubject) || expectedSubject == Guid.Empty)
            return false;
        var account = await FindAdminProvisioningAccountAsync(
            username, firstName, lastName, email, requestId, payloadDigest, cancellationToken);
        if (account is null || account.Subject != expectedSubject) return false;
        if (account.Enabled) return true;

        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        using var readRequest = new HttpRequestMessage(HttpMethod.Get, usersUrl + "/" + subject);
        readRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var readResponse = await client.SendAsync(readRequest, cancellationToken);
        if (readResponse.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
        readResponse.EnsureSuccessStatusCode();
        using var detail = await readResponse.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        if (detail is null || !TryReadAdminProvisioningAccount(
            detail.RootElement, username, firstName, lastName, email, requestId,
            payloadDigest, out var observedSubject, out var enabled)
            || observedSubject != expectedSubject || enabled)
            return false;

        var representation = JsonNode.Parse(detail.RootElement.GetRawText()) as JsonObject;
        if (representation is null) return false;
        representation["enabled"] = true;
        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, usersUrl + "/" + subject);
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        updateRequest.Content = JsonContent.Create(representation);
        using var updateResponse = await client.SendAsync(updateRequest, cancellationToken);
        updateResponse.EnsureSuccessStatusCode();
        return true;
    }

    private static bool TryReadAdminProvisioningAccount(JsonElement user, string username,
        string firstName, string lastName, string email, Guid requestId, string payloadDigest,
        out Guid subject, out bool enabled)
    {
        subject = Guid.Empty;
        enabled = false;
        static string? StringValue(JsonElement element, string key) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (user.ValueKind != JsonValueKind.Object
            || !Guid.TryParseExact(StringValue(user, "id"), "D", out subject) || subject == Guid.Empty
            || StringValue(user, "username") != username
            || StringValue(user, "firstName") != firstName
            || StringValue(user, "lastName") != lastName
            || StringValue(user, "email") != email
            || !user.TryGetProperty("enabled", out var enabledValue)
            || enabledValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !user.TryGetProperty("requiredActions", out var actions)
            || actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() != 0
            || !user.TryGetProperty("attributes", out var attributes)
            || attributes.ValueKind != JsonValueKind.Object)
            return false;
        if (!attributes.TryGetProperty("moonAdminUserProvisioningRequestId", out var requestMarker)
            || requestMarker.ValueKind != JsonValueKind.Array || requestMarker.GetArrayLength() != 1
            || requestMarker[0].ValueKind != JsonValueKind.String
            || requestMarker[0].GetString() != requestId.ToString("D")
            || !attributes.TryGetProperty("moonAdminUserProvisioningPayloadDigest", out var digestMarker)
            || digestMarker.ValueKind != JsonValueKind.Array || digestMarker.GetArrayLength() != 1
            || digestMarker[0].ValueKind != JsonValueKind.String
            || digestMarker[0].GetString() != payloadDigest)
            return false;
        enabled = enabledValue.GetBoolean();
        return true;
    }

    public async Task EnableAsync(string subject, CancellationToken cancellationToken)
    {
        var (usersUrl, token) = await AuthenticateAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{usersUrl}/{subject}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new { enabled = true });
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyDictionary<string, string>> GetRegisteredMobilesAsync(
        IEnumerable<string> subjects, CancellationToken cancellationToken)
    {
        var ids = subjects.Where(subject => Guid.TryParseExact(subject, "D", out _)).Distinct().ToArray();
        var mobiles = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        if (ids.Length == 0 || string.IsNullOrWhiteSpace(configuration["KeycloakProvisioning:ClientSecret"]))
            return mobiles;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var (usersUrl, token) = await AuthenticateAsync(timeout.Token);
            await Parallel.ForEachAsync(ids, new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = timeout.Token
            }, async (subject, ct) =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{usersUrl}/{subject}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                    return;

                using var account = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
                if (account is not null && account.RootElement.TryGetProperty("username", out var username)
                    && username.ValueKind == JsonValueKind.String && NormalizeMobile(username.GetString()) is { } mobile)
                    mobiles.TryAdd(subject, mobile);
            });
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            // Account lookup is optional enrichment of the existing admin data.
        }

        return mobiles;
    }

    internal static string? NormalizeMobile(string? value) =>
        value is not null && System.Text.RegularExpressions.Regex.IsMatch(value, @"\A09[0-9]{9}\z")
            ? value
            : null;

    private async Task<(string UsersUrl, string Token)> AuthenticateAsync(CancellationToken cancellationToken)
    {
        var authority = configuration["KeycloakProvisioning:Authority"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("Keycloak authority is required.");
        const string realmSuffix = "/realms/moon";
        if (!authority.EndsWith(realmSuffix, StringComparison.Ordinal))
            throw new InvalidOperationException("The provisioning client requires the moon realm.");

        var secret = configuration["KeycloakProvisioning:ClientSecret"];
        if (string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("Keycloak provisioning is not configured.");

        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "moon-account-provisioner",
            ["client_secret"] = secret
        });
        using var tokenResponse = await client.PostAsync(
            authority + "/protocol/openid-connect/token", credentials, cancellationToken);
        tokenResponse.EnsureSuccessStatusCode();
        using var token = await tokenResponse.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken)
            ?? throw new InvalidOperationException("Keycloak did not return a token.");
        var accessToken = token.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Keycloak did not return an access token.");
        return (authority[..^realmSuffix.Length] + "/admin/realms/moon/users", accessToken);
    }
}
