using System.Security.Claims;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.AdminManagement;

public enum AdminUserProvisioningOutcome
{
    BadRequest,
    Conflict,
    Pending,
    Active
}

public sealed record AdminUserProvisioningResult(
    AdminUserProvisioningOutcome Outcome,
    Guid RequestId,
    Guid? UserId = null,
    string? Code = null);

public sealed class AdminUserProvisioningService(MoonDbContext db, KeycloakAccountClient keycloak, ClaimsPrincipal? caller = null)
{
    private const string Pending = "PENDING";
    private const string AccountLinked = "ACCOUNT_LINKED";
    private const string Active = "ACTIVE";

    public async Task<AdminUserProvisioningResult> ProvisionAsync(
        ProvisionAdminUser request,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty || request.OrganizationId == Guid.Empty
            || !Guid.TryParseExact(actorSubject, "D", out _)
            || string.IsNullOrWhiteSpace(correlationId)
            || !TryNormalize(request, out var normalized, out var firstName, out var lastName))
            return BadRequest(request.RequestId, "invalid_account_details");

        var digest = CreateDigest(normalized);
        var ensured = await EnsureRequestAsync(normalized, digest, actorSubject, correlationId, ipAddress, ct);
        if (ensured.Failure is not null) return ensured.Failure;
        var requestRow = ensured.Request!;

        KeycloakAdminProvisioningAccount? account;
        try
        {
            if (requestRow.KeycloakSubject is { } storedSubject)
            {
                account = await keycloak.FindAdminProvisioningAccountAsync(
                    normalized.Mobile, firstName, lastName, normalized.Email,
                    normalized.RequestId, digest, ct);
                if (account is null || account.Subject.ToString("D") != storedSubject)
                    return Conflict(normalized.RequestId, "provisioning_account_lineage_conflict");
            }
            else
            {
                var createdSubject = await keycloak.CreateSmsOnlyDisabledAsync(
                    normalized.Mobile, firstName, lastName, normalized.Email,
                    normalized.RequestId, digest, ct);
                account = await keycloak.FindAdminProvisioningAccountAsync(
                    normalized.Mobile, firstName, lastName, normalized.Email,
                    normalized.RequestId, digest, ct);
                if (account is null)
                    return createdSubject is null
                        ? Conflict(normalized.RequestId, "account_exists_or_pending")
                        : PendingResult(normalized.RequestId, "user_provisioning_pending");
                if (createdSubject is not null && account.Subject.ToString("D") != createdSubject)
                    return Conflict(normalized.RequestId, "provisioning_account_lineage_conflict");
            }
        }
        catch (Exception exception) when (IsProviderFailure(exception, ct))
        {
            try
            {
                account = await keycloak.FindAdminProvisioningAccountAsync(
                    normalized.Mobile, firstName, lastName, normalized.Email,
                    normalized.RequestId, digest, ct);
            }
            catch (Exception lookupException) when (IsProviderFailure(lookupException, ct))
            {
                return PendingResult(normalized.RequestId, "user_provisioning_pending");
            }

            if (account is null) return PendingResult(normalized.RequestId, "user_provisioning_pending");
        }

        db.ChangeTracker.Clear();
        var latestRequest = await db.AdminUserProvisioningRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == normalized.RequestId, ct);
        if (latestRequest is null || latestRequest.PayloadDigest != digest
            || latestRequest.CreatedBySubject != actorSubject)
            return Conflict(normalized.RequestId, "admin_user_provisioning_request_conflict");
        if (latestRequest.KeycloakSubject is { } linkedSubject
            && linkedSubject != account.Subject.ToString("D"))
            return Conflict(normalized.RequestId, "provisioning_account_lineage_conflict");
        requestRow = latestRequest;

        if (requestRow.Status is not (Pending or AccountLinked or Active))
            return Conflict(normalized.RequestId, "provisioning_request_state_conflict");
        if (requestRow.Status == Pending && account.Enabled)
            return Conflict(normalized.RequestId, "provisioning_account_activation_state_conflict");
        if (requestRow.Status == Active && !account.Enabled)
            return Conflict(normalized.RequestId, "provisioning_account_activation_state_changed");

        var subject = account.Subject.ToString("D");
        var linked = await LinkAccountAsync(normalized, digest, actorSubject, subject,
            correlationId, ipAddress, ct);
        if (linked.Code is not null) return Conflict(normalized.RequestId, linked.Code);

        if (!account.Enabled)
        {
            try
            {
                var enabled = normalized.RoleCode == SystemRoles.Supervisor
                    ? await keycloak.ActivateProvisionedOrganizationAccountAsync(subject, normalized.Mobile, ct)
                    : await keycloak.EnableAdminProvisioningAccountAsync(
                    subject, normalized.Mobile, firstName, lastName, normalized.Email,
                    normalized.RequestId, digest, ct);
                if (!enabled)
                    return normalized.RoleCode == SystemRoles.Supervisor
                        ? PendingResult(normalized.RequestId, "organization_role_unconfirmed")
                        : Conflict(normalized.RequestId, "provisioning_account_lineage_conflict");
            }
            catch (Exception exception) when (IsProviderFailure(exception, ct))
            {
                try
                {
                    account = await keycloak.FindAdminProvisioningAccountAsync(
                        normalized.Mobile, firstName, lastName, normalized.Email,
                        normalized.RequestId, digest, ct);
                }
                catch (Exception lookupException) when (IsProviderFailure(lookupException, ct))
                {
                    return PendingResult(normalized.RequestId, "user_activation_unconfirmed");
                }

                if (account is null || !account.Enabled)
                    return PendingResult(normalized.RequestId, "user_activation_unconfirmed");
            }
        }

        try
        {
            account = await keycloak.FindAdminProvisioningAccountAsync(
                normalized.Mobile, firstName, lastName, normalized.Email,
                normalized.RequestId, digest, ct);
        }
        catch (Exception exception) when (IsProviderFailure(exception, ct))
        {
            return PendingResult(normalized.RequestId, "user_activation_unconfirmed");
        }

        if (account is null || !account.Enabled)
            return PendingResult(normalized.RequestId, "user_activation_unconfirmed");

        if (normalized.RoleCode == SystemRoles.Supervisor)
        {
            try
            {
                if (!await keycloak.ActivateProvisionedOrganizationAccountAsync(subject, normalized.Mobile, ct, readOnly: true))
                    return PendingResult(normalized.RequestId, "organization_role_unconfirmed");
            }
            catch (Exception exception) when (IsProviderFailure(exception, ct))
            {
                return PendingResult(normalized.RequestId, "organization_role_unconfirmed");
            }
        }

        var activationError = await ActivateLinkedAccountAsync(
            normalized, digest, actorSubject, subject, linked.UserId,
            correlationId, ipAddress, ct);
        if (activationError is not null)
            return Conflict(normalized.RequestId, activationError);

        return new AdminUserProvisioningResult(
            AdminUserProvisioningOutcome.Active, normalized.RequestId, linked.UserId);
    }

    private async Task<bool> CanProvisionAsync(CancellationToken ct) =>
        caller is null || (await new ScopedCapabilityService(db).AuthorizeAsync(
            caller, "moon", null, PrincipalCapabilityBoundary.ManageSubordinateAccess, ct)).Allowed;

    private async Task<EnsureRequestResult> EnsureRequestAsync(
        ProvisionAdminUser request, string digest, string actorSubject,
        string correlationId, string? ipAddress, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await CanProvisionAsync(ct)) return new(null, BadRequest(request.RequestId, "admin_access_denied"));
        await LockWritesAsync(ct);

        var organization = await db.Organizations.FromSqlInterpolated(
            $"SELECT * FROM moon.organizations WHERE \"Id\" = {request.OrganizationId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (organization is null || organization.Status != "active")
            return new(null, BadRequest(request.RequestId, "active_organization_required"));

        var role = await db.Roles.SingleOrDefaultAsync(x => x.Code == request.RoleCode, ct);
        if (role is null || !PanelMembershipAdmission.AllowsGenericGrant(
            organization.Type, role.Id, role.Code))
            return new(null, BadRequest(request.RequestId, "role_organization_mismatch"));

        var row = await db.AdminUserProvisioningRequests.SingleOrDefaultAsync(
            x => x.Id == request.RequestId, ct);
        if (row is not null)
        {
            if (row.PayloadDigest != digest || row.CreatedBySubject != actorSubject)
                return new(null, Conflict(request.RequestId, "admin_user_provisioning_request_conflict"));
            await transaction.CommitAsync(ct);
            return new(row, null);
        }

        row = new AdminUserProvisioningRequest
        {
            Id = request.RequestId,
            PayloadDigest = digest,
            CreatedBySubject = actorSubject,
            Status = Pending,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        db.AdminUserProvisioningRequests.Add(row);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(
            actorSubject, "admin.user.provisioning_requested", "admin_user_provisioning_request",
            request.RequestId.ToString("D"), correlationId,
            OrganizationId: request.OrganizationId.ToString("D"),
            AfterJson: JsonSerializer.Serialize(new { requestId = request.RequestId, request.RoleCode, status = Pending }),
            IpAddress: ipAddress), ct);
        await transaction.CommitAsync(ct);
        return new(row, null);
    }

    private async Task<LinkResult> LinkAccountAsync(
        ProvisionAdminUser request, string digest, string actorSubject, string subject,
        string correlationId, string? ipAddress, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await CanProvisionAsync(ct)) return new(Guid.Empty, "admin_access_denied");
        await LockWritesAsync(ct);

        var row = await db.AdminUserProvisioningRequests.SingleOrDefaultAsync(x => x.Id == request.RequestId, ct);
        if (row is null || row.PayloadDigest != digest || row.CreatedBySubject != actorSubject
            || row.Status is not (Pending or AccountLinked or Active)
            || row.Status == Pending && (row.KeycloakSubject is not null || row.UserId is not null)
            || row.Status != Pending && (row.KeycloakSubject != subject || row.UserId is null))
            return new(Guid.Empty, "admin_user_provisioning_request_conflict");

        var organization = await db.Organizations.FromSqlInterpolated(
            $"SELECT * FROM moon.organizations WHERE \"Id\" = {request.OrganizationId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (organization is null || organization.Status != "active")
            return new(Guid.Empty, "active_organization_required");
        var role = await db.Roles.SingleOrDefaultAsync(x => x.Code == request.RoleCode, ct);
        if (role is null || !PanelMembershipAdmission.AllowsGenericGrant(organization.Type, role.Id, role.Code))
            return new(Guid.Empty, "role_organization_mismatch");

        var user = await db.Users.SingleOrDefaultAsync(x => x.ExternalSubject == subject, ct);
        if (row.UserId is null)
        {
            if (user is not null)
                return new(Guid.Empty, "provisioning_user_lineage_conflict");
            user = new AppUser { ExternalSubject = subject, DisplayName = request.DisplayName, IsActive = false };
            db.Users.Add(user);
            db.Memberships.Add(new Membership
            {
                UserId = user.Id,
                OrganizationId = organization.Id,
                RoleId = role.Id,
                IsActive = false
            });
        }
        else
        {
            if (user is null || user.Id != row.UserId || user.DisplayName != request.DisplayName)
                return new(Guid.Empty, "provisioning_user_lineage_conflict");
            var memberships = await db.Memberships.Where(x => x.UserId == user.Id).ToListAsync(ct);
            if (memberships.Count != 1
                || memberships[0].OrganizationId != organization.Id
                || memberships[0].RoleId != role.Id
                || row.Status != Active && (user.IsActive || memberships[0].IsActive)
                || row.Status == Active && (!user.IsActive || !memberships[0].IsActive))
                return new(Guid.Empty, "provisioning_membership_lineage_conflict");
        }

        var changed = row.KeycloakSubject != subject || row.UserId != user.Id || row.Status == Pending;
        if (changed)
        {
            row.KeycloakSubject = subject;
            row.UserId = user.Id;
            if (row.Status != Active) row.Status = AccountLinked;
            row.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(
                actorSubject, "admin.user.provisioning_linked", "admin_user_provisioning_request",
                request.RequestId.ToString("D"), correlationId,
                OrganizationId: organization.Id.ToString("D"),
                AfterJson: JsonSerializer.Serialize(new
                {
                    requestId = request.RequestId, userId = user.Id, roleCode = role.Code, status = row.Status
                }),
                IpAddress: ipAddress), ct);
        }
        await transaction.CommitAsync(ct);
        return new(user.Id, null);
    }

    private async Task<string?> ActivateLinkedAccountAsync(
        ProvisionAdminUser request, string digest, string actorSubject, string subject,
        Guid userId, string correlationId, string? ipAddress, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await CanProvisionAsync(ct)) return "admin_access_denied";
        await LockWritesAsync(ct);

        var row = await db.AdminUserProvisioningRequests.SingleOrDefaultAsync(x => x.Id == request.RequestId, ct);
        if (row is null || row.PayloadDigest != digest || row.CreatedBySubject != actorSubject
            || row.KeycloakSubject != subject || row.UserId != userId
            || row.Status is not (AccountLinked or Active))
            return "admin_user_provisioning_request_conflict";

        var organization = await db.Organizations.FromSqlInterpolated(
            $"SELECT * FROM moon.organizations WHERE \"Id\" = {request.OrganizationId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (organization is null || organization.Status != "active")
            return "active_organization_required";
        var role = await db.Roles.SingleOrDefaultAsync(x => x.Code == request.RoleCode, ct);
        if (role is null || !PanelMembershipAdmission.AllowsGenericGrant(organization.Type, role.Id, role.Code))
            return "role_organization_mismatch";

        var user = await db.Users.FromSqlInterpolated(
            $"SELECT * FROM moon.users WHERE \"Id\" = {userId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (user is null || user.ExternalSubject != subject || user.DisplayName != request.DisplayName)
            return "provisioning_user_lineage_conflict";
        var memberships = await db.Memberships.FromSqlInterpolated(
            $"SELECT * FROM moon.memberships WHERE \"UserId\" = {userId} FOR UPDATE").ToListAsync(ct);
        if (memberships.Count != 1 || memberships[0].OrganizationId != organization.Id
            || memberships[0].RoleId != role.Id)
            return "provisioning_membership_lineage_conflict";

        var membership = memberships[0];
        if (row.Status == Active)
        {
            if (!user.IsActive || !membership.IsActive)
                return "provisioning_activation_state_changed";
            await transaction.CommitAsync(ct);
            return null;
        }
        if (user.IsActive || membership.IsActive)
            return "provisioning_activation_state_conflict";

        user.IsActive = true;
        membership.IsActive = true;
        row.Status = Active;
        row.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(
            actorSubject, "admin.user.provisioning_activated", "admin_user_provisioning_request",
            request.RequestId.ToString("D"), correlationId,
            OrganizationId: organization.Id.ToString("D"),
            AfterJson: JsonSerializer.Serialize(new
            {
                requestId = request.RequestId, userId = user.Id, roleCode = role.Code, status = Active
            }),
            IpAddress: ipAddress), ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    private async Task LockWritesAsync(CancellationToken ct) =>
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('moon.admin-user-provisioning.write', 0))", ct);

    private static bool TryNormalize(
        ProvisionAdminUser request, out ProvisionAdminUser normalized,
        out string firstName, out string lastName)
    {
        normalized = request;
        firstName = string.Empty;
        lastName = string.Empty;
        var mobile = request.Mobile?.Trim() ?? string.Empty;
        var displayName = Regex.Replace(request.DisplayName?.Trim() ?? string.Empty, @"\s+", " ");
        var email = request.Email?.Trim() ?? string.Empty;
        var roleCode = request.RoleCode?.Trim() ?? string.Empty;
        if (!Regex.IsMatch(mobile, @"\A09[0-9]{9}\z") || displayName.Length is 0 or > 120
            || email.Length is 0 or > 254 || roleCode.Length is 0 or > 80
            || !MailAddress.TryCreate(email, out var address) || address.Address != email
            || !request.ConfirmAccess)
            return false;
        var names = displayName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length != 2) return false;
        firstName = names[0];
        lastName = names[1];
        normalized = request with
        {
            Mobile = mobile,
            DisplayName = displayName,
            Email = email,
            RoleCode = roleCode
        };
        return true;
    }

    private static string CreateDigest(ProvisionAdminUser request)
    {
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            organizationId = request.OrganizationId.ToString("D"),
            roleCode = request.RoleCode,
            mobile = request.Mobile,
            displayName = request.DisplayName,
            email = request.Email,
            confirmAccess = request.ConfirmAccess
        });
        return Convert.ToHexString(SHA256.HashData(canonical));
    }

    private static bool IsProviderFailure(Exception exception, CancellationToken ct) =>
        !ct.IsCancellationRequested
        && (exception is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException);

    private static AdminUserProvisioningResult BadRequest(Guid requestId, string code) =>
        new(AdminUserProvisioningOutcome.BadRequest, requestId, Code: code);

    private static AdminUserProvisioningResult Conflict(Guid requestId, string code) =>
        new(AdminUserProvisioningOutcome.Conflict, requestId, Code: code);

    private static AdminUserProvisioningResult PendingResult(Guid requestId, string code) =>
        new(AdminUserProvisioningOutcome.Pending, requestId, Code: code);

    private sealed record EnsureRequestResult(
        AdminUserProvisioningRequest? Request,
        AdminUserProvisioningResult? Failure);

    private sealed record LinkResult(Guid UserId, string? Code);
}
