using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record KeycloakAdminProvisioningAccount(Guid Subject, bool Enabled);

public sealed class KeycloakAccountClient(HttpClient client, IConfiguration configuration) : IMoonInternalRoleVerifier, IPrincipalAppointmentEligibility, IPrincipalSessionVerifier, IPrincipalOnlineSessionTerminator, IMoonPrincipalTargetAccount, IInternalUserAccountCreation, IExistingAinehManagerRoleReadback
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
            || rows.RootElement[0].ValueKind != JsonValueKind.Object
            || !rows.RootElement[0].TryGetProperty("id", out var id)
            || id.ValueKind != JsonValueKind.String
            || !Guid.TryParseExact(id.GetString(), "D", out var subject)
            || subject == Guid.Empty)
            return null;
        using var detail = await Read(usersUrl + "/" + subject.ToString("D"));
        if (detail is null || !TryReadAdminProvisioningAccount(detail.RootElement, username, firstName,
            lastName, email, requestId, payloadDigest, out var verifiedSubject, out var enabled)
            || verifiedSubject != subject)
            return null;
        return new KeycloakAdminProvisioningAccount(subject, enabled);
    }

    internal Task<bool> ActivateProvisionedOrganizationAccountAsync(string subject, string mobile,
        CancellationToken ct, bool readOnly = false) =>
        ActivateExactSmsAccountAsync(subject, mobile,
            new AccountRoleDefinition(GovernedAccountKind.OrganizationManager, SystemRoles.Supervisor,
                "organization", "دسترسی پنل سازمان", false),
            checkAdditionalMappings: true, ct: ct, readOnly: readOnly);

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

    Task<Guid?> IInternalUserAccountCreation.CreateDisabledInternalUserAsync(string mobile,CancellationToken ct)
        => CreateInternalUserAsync(mobile,null,null,null,ct);
    Task<bool> IInternalUserAccountCreation.IsDisabledInternalUserAsync(Guid subject,string mobile,CancellationToken ct)
        => ReadDisabledInternalUserAsync(subject,mobile,null,null,null,ct);
    Task<Guid?> IInternalUserAccountCreation.CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,CancellationToken ct)
        => CreateInternalUserAsync(mobile,firstName,lastName,null,ct);
    Task<Guid?> IInternalUserAccountCreation.CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => CreateInternalUserAsync(mobile,firstName,lastName,requestId,ct);
    Task<Guid?> IInternalUserAccountCreation.FindNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => FindInternalUserAsync(mobile,firstName,lastName,requestId,ct);
    Task<bool> IInternalUserAccountCreation.IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,CancellationToken ct)
        => ReadDisabledInternalUserAsync(subject,mobile,firstName,lastName,null,ct);
    Task<bool> IInternalUserAccountCreation.IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        => ReadDisabledInternalUserAsync(subject,mobile,firstName,lastName,requestId,ct);

    private async Task<Guid?> CreateInternalUserAsync(string mobile,string? firstName,string? lastName,Guid? requestId,CancellationToken ct)
    {
        if (NormalizeMobile(mobile) != mobile || requestId == Guid.Empty) return null;
        var (usersUrl, token) = await AuthenticateAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, usersUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var attributes = requestId is Guid marker
            ? new Dictionary<string,string[]> { ["moonInternalUserRequestId"] = [marker.ToString("D")] }
            : null;
        object payload;
        if (firstName is null || lastName is null)
            payload = attributes is null
                ? new { username = mobile, enabled = false, requiredActions = Array.Empty<string>() }
                : new { username = mobile, enabled = false, requiredActions = Array.Empty<string>(), attributes };
        else
            payload = attributes is null
                ? new { username = mobile, firstName, lastName, enabled = false, requiredActions = Array.Empty<string>() }
                : new { username = mobile, firstName, lastName, enabled = false, requiredActions = Array.Empty<string>(), attributes };
        request.Content = JsonContent.Create(payload);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) return null;
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != System.Net.HttpStatusCode.Created)
            throw new InvalidOperationException("Keycloak did not confirm user creation.");
        var subject = response.Headers.Location?.OriginalString.TrimEnd('/').Split('/').Last();
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty)
            throw new InvalidOperationException("Keycloak did not return the new user ID.");
        return id;
    }

    private async Task<Guid?> FindInternalUserAsync(string mobile,string? firstName,string? lastName,Guid requestId,CancellationToken ct)
    {
        if (requestId == Guid.Empty || NormalizeMobile(mobile) != mobile) return null;
        var (usersUrl, token) = await AuthenticateAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            usersUrl + "?username=" + Uri.EscapeDataString(mobile) + "&exact=true");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var users = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        if (users is null || users.RootElement.ValueKind != JsonValueKind.Array
            || users.RootElement.GetArrayLength() != 1) return null;
        var user = users.RootElement[0];
        if (!MatchesInternalUserRequest(user,mobile,firstName,lastName,requestId)
            || !user.TryGetProperty("id",out var id) || id.ValueKind != JsonValueKind.String
            || !Guid.TryParseExact(id.GetString(),"D",out var subject) || subject == Guid.Empty)
            return null;
        return await ReadDisabledInternalUserAsync(subject,mobile,firstName,lastName,requestId,ct)
            ? subject : null;
    }

    private static bool MatchesInternalUserRequest(JsonElement user,string mobile,string? firstName,string? lastName,Guid requestId) =>
        user.ValueKind == JsonValueKind.Object
        && user.TryGetProperty("username",out var username) && username.ValueKind == JsonValueKind.String
        && username.GetString() == mobile
        && (firstName is null || user.TryGetProperty("firstName",out var first) && first.ValueKind == JsonValueKind.String && first.GetString() == firstName)
        && (lastName is null || user.TryGetProperty("lastName",out var last) && last.ValueKind == JsonValueKind.String && last.GetString() == lastName)
        && user.TryGetProperty("enabled",out var enabled) && enabled.ValueKind == JsonValueKind.False
        && user.TryGetProperty("requiredActions",out var actions) && actions.ValueKind == JsonValueKind.Array
        && actions.GetArrayLength() == 0
        && HasInternalUserRequestMarker(user,requestId);

    private static bool HasInternalUserRequestMarker(JsonElement user,Guid requestId) =>
        user.TryGetProperty("attributes",out var attributes) && attributes.ValueKind == JsonValueKind.Object
        && attributes.TryGetProperty("moonInternalUserRequestId",out var marker) && marker.ValueKind == JsonValueKind.Array
        && marker.GetArrayLength() == 1 && marker[0].ValueKind == JsonValueKind.String
        && marker[0].GetString() == requestId.ToString("D");

    private async Task<bool> ReadDisabledInternalUserAsync(Guid subject,string mobile,string? firstName,string? lastName,Guid? requestId,CancellationToken ct)
    {
        if (subject == Guid.Empty || NormalizeMobile(mobile) != mobile) return false;
        var (usersUrl, token) = await AuthenticateAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, usersUrl + "/" + subject.ToString("D"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        using var account = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        return account?.RootElement is JsonElement user && user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            && Guid.TryParseExact(id.GetString(), "D", out var observed) && observed == subject
            && user.TryGetProperty("username", out var username) && username.ValueKind == JsonValueKind.String
            && username.GetString() == mobile
            && (firstName is null||(user.TryGetProperty("firstName",out var first)&&first.ValueKind==JsonValueKind.String&&first.GetString()==firstName))
            && (lastName is null||(user.TryGetProperty("lastName",out var last)&&last.ValueKind==JsonValueKind.String&&last.GetString()==lastName))
            && user.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False
            && user.TryGetProperty("requiredActions", out var actions) && actions.ValueKind == JsonValueKind.Array
            && actions.GetArrayLength() == 0
            && (requestId is null || HasInternalUserRequestMarker(user,requestId.Value));
    }

    // Only the two existing representative provisioning workflows may use
    // this operation. The caller must own the committed pending activation
    // lineage and hold the appropriate manager/target locks. No generic role
    // assignment, manager elevation, password, or search by username.
    internal Task<bool> ActivateRepresentativeAsync(string subject, string mobile,
        AccountApprovalTarget target, CancellationToken ct) =>
        target is AccountApprovalTarget.CompanyRepresentative or AccountApprovalTarget.StartupRepresentative
            ? ActivateExactSmsAccountAsync(subject, mobile, AccountRoleContract.ResolveApprovalTarget(target)!, false, ct)
            : Task.FromResult(false);

    Task<bool> IInternalUserAccountCreation.ActivateInternalUserAsync(Guid subject, string mobile,
        AccountApprovalTarget target, CancellationToken ct) =>
        target is AccountApprovalTarget.InternalMoonUser or AccountApprovalTarget.InternalCreativeHouseUser
            or AccountApprovalTarget.InternalOrganizationUser
            ? ActivateExactSmsAccountAsync(subject.ToString("D"), mobile, AccountRoleContract.ResolveApprovalTarget(target)!, true, ct)
            : Task.FromResult(false);

    private async Task<bool> ActivateExactSmsAccountAsync(string subject, string mobile,
        AccountRoleDefinition definition, bool checkAdditionalMappings, CancellationToken ct, bool readOnly = false)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty || NormalizeMobile(mobile) != mobile)
            return false;
        var (usersUrl, token) = await AuthenticateAsync(ct);
        var accountUrl = usersUrl + "/" + subject;
        var mappings = accountUrl + "/role-mappings/realm";
        async Task<JsonDocument?> Read(string url)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        }
        async Task Write(HttpMethod method, string url, object body)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
        }
        static string? Value(JsonElement element, string key) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        async Task<bool?> ReadEnabled()
        {
            using var user = await Read(accountUrl);
            if (user is null || Value(user.RootElement, "id") != subject ||
                Value(user.RootElement, "username") != mobile ||
                !user.RootElement.TryGetProperty("requiredActions", out var actions) ||
                actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() != 0 ||
                !user.RootElement.TryGetProperty("enabled", out var enabled) ||
                enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            return enabled.GetBoolean();
        }
        using var role = await Read(usersUrl[..^"/users".Length] + "/roles/" + definition.RoleCode);
        if (role is null || Value(role.RootElement, "name") != definition.RoleCode ||
            !Guid.TryParseExact(Value(role.RootElement, "id"), "D", out _) ||
            !role.RootElement.TryGetProperty("clientRole", out var clientRole) || clientRole.ValueKind != JsonValueKind.False ||
            !role.RootElement.TryGetProperty("composite", out var composite) || composite.ValueKind != JsonValueKind.False)
            return false;
        var roleId = Value(role.RootElement, "id");
        async Task<bool?> ReadMapping(string url)
        {
            using var rows = await Read(url);
            if (rows is null || rows.RootElement.ValueKind != JsonValueKind.Array) return null;
            var found = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.RootElement.EnumerateArray())
            {
                var name = Value(row, "name");
                if (name is null || !seen.Add(name) || !Guid.TryParseExact(Value(row, "id"), "D", out _) ||
                    !row.TryGetProperty("clientRole", out var cr) || cr.ValueKind != JsonValueKind.False)
                    return null;
                if (name == definition.RoleCode)
                {
                    if (Value(row, "id") != roleId) return null;
                    found = true;
                }
                else if (name is not ("default-roles-moon" or "offline_access" or "uma_authorization"))
                    return null;
            }
            return found;
        }
        async Task<bool> AdditionalMappingsAreClear()
        {
            if (!checkAdditionalMappings) return true;
            using var assigned = await Read(accountUrl + "/role-mappings");
            using var groups = await Read(accountUrl + "/groups");
            if (assigned is null || assigned.RootElement.ValueKind != JsonValueKind.Object
                || groups is null || groups.RootElement.ValueKind != JsonValueKind.Array
                || groups.RootElement.GetArrayLength() != 0) return false;
            return !assigned.RootElement.TryGetProperty("clientMappings", out var clients)
                || clients.ValueKind == JsonValueKind.Null
                || clients.ValueKind == JsonValueKind.Object && !clients.EnumerateObject().Any();
        }

        if (!await AdditionalMappingsAreClear()) return false;
        var active = await ReadEnabled();
        var direct = await ReadMapping(mappings);
        var effective = await ReadMapping(mappings + "/composite");
        if (active is null || direct is null || effective is null || direct != effective)
            return false;
        // A prior successful enable with lost ACK can resume only if the
        // exact expected role is already present. Never elevate an enabled
        // legacy/conflicting account, or silently remove unexpected roles.
        if (readOnly)
            return active.Value && direct.Value && await ReadEnabled() == true &&
                await ReadMapping(mappings) == true && await ReadMapping(mappings + "/composite") == true &&
                await AdditionalMappingsAreClear();
        if (active.Value) return direct.Value;
        if (!direct.Value)
            await Write(HttpMethod.Post, mappings, new[] { role.RootElement.Clone() });
        if (await ReadEnabled() != false || await ReadMapping(mappings) != true ||
            await ReadMapping(mappings + "/composite") != true || !await AdditionalMappingsAreClear()) return false;
        await Write(HttpMethod.Put, accountUrl, new { enabled = true });
        return await ReadEnabled() == true && await ReadMapping(mappings) == true &&
            await ReadMapping(mappings + "/composite") == true && await AdditionalMappingsAreClear();
    }

    // Existing-account reconciliation is strictly read-only against Keycloak.
    // In particular, never enter disabled-account provisioning from this path.
    public async Task<bool> VerifyExistingAinehManagerRoleAsync(string subject, CancellationToken ct)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var mobiles = await GetRegisteredMobilesAsync([subject], timeout.Token);
            if (!mobiles.TryGetValue(subject, out var mobile)) return false;
            return await ActivateExactSmsAccountAsync(subject, mobile,
                AccountRoleContract.Resolve(GovernedAccountKind.CreativeHouseManager)!, true, timeout.Token, readOnly: true);
        }
        catch (Exception e) when (!ct.IsCancellationRequested &&
            e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        { return false; }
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

    // Read-only live realm check; neither local membership nor an old token proves
    // current target eligibility. Missing provisioning access fails closed.
    public Task<bool> IsActiveMoonAdminAsync(string subject,CancellationToken ct) =>
        VerifyRoleAsync(subject,SystemRoles.SystemAdmin,false,ct);

    public Task<bool> CanAppointAsync(string subject,string role,CancellationToken ct) =>
        role is SystemRoles.ProductOwner or SystemRoles.Supervisor
            or AccountRoleContract.CreativeHouseManager or AccountRoleContract.OrganizationManager
            ? VerifyRoleAsync(subject,role,true,ct) : Task.FromResult(false);

    private async Task<bool> VerifyRoleAsync(string subject,string requiredRole,bool requireMobile,CancellationToken ct)
    {
        if(!Guid.TryParseExact(subject,"D",out _))return false;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var (usersUrl,token)=await AuthenticateAsync(timeout.Token);
            async Task<JsonDocument?> Read(string url)
            {
                using var request=new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                using var response=await client.SendAsync(request,timeout.Token);
                return response.IsSuccessStatusCode?await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token):null;
            }
            var userUrl=usersUrl+"/"+subject;
            using var user=await Read(userUrl);
            if(user is null||user.RootElement.ValueKind!=JsonValueKind.Object
                ||!user.RootElement.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||id.GetString()!=subject
                ||!user.RootElement.TryGetProperty("enabled",out var enabled)||enabled.ValueKind!=JsonValueKind.True)return false;
            if(requireMobile&&(!user.RootElement.TryGetProperty("username",out var username)
                ||username.ValueKind!=JsonValueKind.String||NormalizeMobile(username.GetString()) is null))return false;
            using var roles=await Read(userUrl+"/role-mappings/realm/composite");
            return roles is not null && MatchesPrincipalRealmRole(roles.RootElement,requiredRole);
        }
        catch(Exception e) when(!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return false;}
    }

    private static bool MatchesPrincipalRealmRole(JsonElement rows,string requiredRole)
    {
        if(rows.ValueKind!=JsonValueKind.Array)return false;
        var names=new List<string>();
        foreach(var row in rows.EnumerateArray())
        {
            if(row.ValueKind!=JsonValueKind.Object||!row.TryGetProperty("name",out var name)
                ||name.ValueKind!=JsonValueKind.String||!row.TryGetProperty("clientRole",out var clientRole)
                ||clientRole.ValueKind!=JsonValueKind.False)return false;
            names.Add(name.GetString()!);
        }
        if(!names.Contains(requiredRole,StringComparer.Ordinal))return false;
        if(requiredRole==AccountRoleContract.CreativeHouseManager)
            return AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.CreativeHouseManager,names);
        if(requiredRole==AccountRoleContract.OrganizationManager)
            return AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.OrganizationManager,names);
        return !names.Any(AccountRoleContract.IsStagedRole);
    }

    // Resolve the currently enabled company account, not a historical application number alone.
    public async Task<string?> ReadCompanyNotificationMobileAsync(string subject,CancellationToken ct)
    {
        if(!await VerifyRoleAsync(subject,SystemRoles.Company,true,ct))return null;
        var mobiles=await GetRegisteredMobilesAsync([subject],ct);
        return mobiles.TryGetValue(subject,out var mobile)?mobile:null;
    }

    public Task<string?> ReadEligibleMobileAsync(string subject,CancellationToken ct) =>
        ReadVerifiedMobileAsync(subject,null,SystemRoles.SystemAdmin,ct);

    public Task<string?> ReadCurrentMobileAsync(string subject,string sessionId,string role,CancellationToken ct) =>
        IsOpaqueSessionId(sessionId) ? ReadVerifiedMobileAsync(subject,sessionId,role,ct) : Task.FromResult<string?>(null);

    private async Task<string?> ReadVerifiedMobileAsync(string subject,string? sessionId,string role,CancellationToken ct)
    {
        if(!Guid.TryParseExact(subject,"D",out _)
            ||role is not (SystemRoles.ProductOwner or SystemRoles.Supervisor or SystemRoles.SystemAdmin
                or AccountRoleContract.CreativeHouseManager or AccountRoleContract.OrganizationManager)
            ||(sessionId is null&&role!=SystemRoles.SystemAdmin))return null;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var (usersUrl,token)=await AuthenticateAsync(timeout.Token);
            async Task<JsonDocument?> Read(string suffix)
            {
                using var request=new HttpRequestMessage(HttpMethod.Get,usersUrl+"/"+subject+suffix);
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                using var response=await client.SendAsync(request,timeout.Token);
                return response.IsSuccessStatusCode?await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token):null;
            }
            static string? StringProperty(JsonElement e,string key)=>
                e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
            using var account=await Read("");
            if(account is null||StringProperty(account.RootElement,"id")!=subject
                ||!account.RootElement.TryGetProperty("enabled",out var enabled)||enabled.ValueKind!=JsonValueKind.True
                ||NormalizeMobile(StringProperty(account.RootElement,"username")) is not string mobile)return null;
            using var roles=await Read("/role-mappings/realm/composite");
            if(roles is null||!MatchesPrincipalRealmRole(roles.RootElement,role))return null;
            if(sessionId is null)return mobile; // owner appointment checks live account, not a login session
            using var sessions=await Read("/sessions");
            if(sessions is null||sessions.RootElement.ValueKind!=JsonValueKind.Array||!sessions.RootElement.EnumerateArray().Any(s=>
                StringProperty(s,"id")==sessionId&&StringProperty(s,"userId")==subject
                &&s.TryGetProperty("clients",out var clients)&&clients.ValueKind==JsonValueKind.Object
                &&clients.EnumerateObject().Any(c=>c.Value.ValueKind==JsonValueKind.String&&c.Value.GetString()=="moon-web")))return null;
            return mobile;
        }
        catch(Exception e) when(!ct.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return null;}
    }

    // Internal, exact-account cleanup after a persisted principal revocation.
    // Never call from arbitrary user input or before the revocation commits.
    public async Task<bool> TerminatePriorOnlineSessionsAsync(string subject,DateTimeOffset revokedAt,CancellationToken ct)
    {
        if(!Guid.TryParseExact(subject,"D",out _)||revokedAt==default||revokedAt>DateTimeOffset.UtcNow)return false;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var (usersUrl,token)=await AuthenticateAsync(timeout.Token);
            async Task<HttpResponseMessage> Send(HttpMethod method,string url)
            {
                using var request=new HttpRequestMessage(method,url);
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
                return await client.SendAsync(request,timeout.Token);
            }
            async Task<List<string>?> Prior()
            {
                using var response=await Send(HttpMethod.Get,usersUrl+"/"+subject+"/sessions");
                if(!response.IsSuccessStatusCode)return null;
                using var rows=await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token);
                if(rows is null||rows.RootElement.ValueKind!=JsonValueKind.Array)return null;
                var result=new List<string>();
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var row in rows.RootElement.EnumerateArray())
                {
                    if(row.ValueKind!=JsonValueKind.Object||!row.TryGetProperty("userId",out var u)||u.ValueKind!=JsonValueKind.String||u.GetString()!=subject
                        ||!row.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||!IsOpaqueSessionId(id.GetString())
                        ||!seen.Add(id.GetString()!)||!row.TryGetProperty("start",out var start)||start.ValueKind!=JsonValueKind.Number
                        ||!start.TryGetInt64(out var millis)||millis<=0||millis>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())return null;
                    // Keycloak reports session start in epoch milliseconds.
                    // Delete only sessions started no later than the revocation.
                    if(millis<=revokedAt.ToUnixTimeMilliseconds())result.Add(id.GetString()!);
                }
                return result;
            }
            var prior=await Prior();
            if(prior is null)return false;
            var realmUrl=usersUrl[..^"/users".Length];
            foreach(var sid in prior)
            {
                using var deleted=await Send(HttpMethod.Delete,realmUrl+"/sessions/"+Uri.EscapeDataString(sid)+"?isOffline=false");
                if(deleted.StatusCode is not (System.Net.HttpStatusCode.NoContent or System.Net.HttpStatusCode.NotFound))return false;
            }
            // A 404 or a successful DELETE alone is not completion.
            return await Prior() is {Count:0};
        }
        catch(Exception e) when(!ct.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return false;}
    }

    // OIDC sid is opaque; Keycloak 26.6+ no longer uses UUIDs.
    // Bound input for resource safety, reject controls/whitespace, compare exact
    // ordinal values from the authoritative session inventory. Never parse as GUID.
    internal static bool IsOpaqueSessionId(string? value) =>
        value is {Length:>0 and <=512} && !value.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c));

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
