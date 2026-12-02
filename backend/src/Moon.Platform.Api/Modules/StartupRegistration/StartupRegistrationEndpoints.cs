using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.StartupRegistration;

public sealed class StartupApplication
{
    public Guid Id { get; init; } = Guid.NewGuid();
    [MaxLength(48)] public required string TrackingCode { get; set; }
    [MaxLength(160)] public required string Name { get; init; }
    [MaxLength(120)] public required string ContactName { get; init; }
    [MaxLength(11)] public required string Mobile { get; init; }
    [MaxLength(254)] public required string Email { get; init; }
    [MaxLength(4000)] public required string Description { get; init; }
    [MaxLength(4000)] public string? Team { get; init; }
    [MaxLength(4000)] public string? Product { get; init; }
    [MaxLength(200)] public string? Audience { get; init; }
    public byte[]? PitchDeck { get; init; }
    [MaxLength(10)] public string? NationalId { get; init; }
    public byte[]? Logo { get; init; }
    public byte[]? LegalDocument { get; init; }
    public byte[]? IdentityDocument { get; init; }
    [MaxLength(32)] public string Status { get; set; } = "pending_review";
    [MaxLength(2000)] public string? RejectionReason { get; set; }
    [MaxLength(36)] public string? ActivationSubject { get; set; }
    public Guid? ActivatedOrganizationId { get; set; }
    public DateTimeOffset SubmittedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ApproveStartupApplicationRequest(bool ConfirmReview);
public sealed record RejectStartupApplicationRequest(bool ConfirmReview, string? Reason, Guid CommandId);

internal sealed record StartupMobileRequest(string? Mobile, string? Code);
internal sealed record TrackStartupApplicationRequest(string? TrackingCode, string? Mobile, string? MobileVerification);

public static class StartupRegistrationEndpoints
{
    public static void MapStartupRegistrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapStartupBankAccountEndpoints();
        endpoints.MapGet("/api/v1/startup-panel/profile", async Task<IResult> (
            ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var subject = caller.FindFirstValue("sub");
            if (string.IsNullOrWhiteSpace(subject) || !caller.HasClaim("roles", SystemRoles.Startup))
                return Results.Forbid();

            var rows = await (from application in db.Set<StartupApplication>().AsNoTracking()
                join organization in db.Organizations on application.ActivatedOrganizationId equals (Guid?)organization.Id
                join membership in db.Memberships on organization.Id equals membership.OrganizationId
                join user in db.Users on membership.UserId equals user.Id
                where application.Status == "approved" && application.ActivationSubject == subject
                    && organization.Type == "startup" && organization.Status == "active"
                    && membership.IsActive && membership.RoleId == SystemRoles.StartupId
                    && user.IsActive && user.ExternalSubject == subject
                select new
                {
                    application.Name, application.ContactName, application.Email, application.Description,
                    application.Product, application.Team, application.Audience,
                    HasPitchDeck = application.PitchDeck != null,
                    HasLegalDocument = application.LegalDocument != null,
                    HasIdentityDocument = application.IdentityDocument != null
                }).Take(2).ToListAsync(ct);
            if (rows.Count > 1) return Results.Conflict();
            return rows.Count == 1 ? Results.Ok(rows[0]) : Results.NoContent();
        }).RequireAuthorization();

        var registration = endpoints.MapGroup("/api/v1/public/startup-applications").AllowAnonymous();

        registration.MapGet("/mobile-verification", (StartupMobileVerification verification) =>
            Results.Ok(new { required = verification.Enabled }));
        registration.MapPost("/mobile-verification/send", async Task<IResult> (
            StartupMobileRequest request, HttpContext context, StartupMobileVerification verification, ISmsProvider sms, CancellationToken ct) =>
            StartupMobileVerification.IsMobile(request.Mobile)
                ? await verification.SendAsync(request.Mobile!, context, sms, ct)
                : Results.BadRequest());
        registration.MapPost("/mobile-verification/confirm", IResult (
            StartupMobileRequest request, StartupMobileVerification verification) =>
        {
            if (!verification.Enabled || !StartupMobileVerification.IsMobile(request.Mobile)
                || request.Code is not { Length: 6 } || !request.Code.All(char.IsAsciiDigit))
                return Results.BadRequest();
            var token = verification.Verify(request.Mobile!, request.Code);
            return token is null ? Results.BadRequest() : Results.Ok(new { token });
        });

        registration.MapPost("/", async Task<IResult> (
            HttpRequest request, MoonDbContext db, StartupMobileVerification verification, CancellationToken ct) =>
        {
            const int maxDocumentSize = 15 * 1024 * 1024;
            if (!request.HasFormContentType || request.ContentLength > 28 * 1024 * 1024 + 64 * 1024)
                return Results.BadRequest(new { code = "invalid_startup_application" });

            var form = await request.ReadFormAsync(ct);
            var name = form["name"].ToString().Trim();
            var contact = form["contactName"].ToString().Trim();
            var mobile = form["mobile"].ToString().Trim();
            var email = form["email"].ToString().Trim();
            var description = form["description"].ToString().Trim();
            var team = form["team"].ToString().Trim();
            var product = form["product"].ToString().Trim();
            var audience = form["audience"].ToString().Trim();
            var pitchDeck = form.Files.GetFile("pitchDeck");
            var nationalId = form["nationalId"].ToString().Trim();
            var logo = form.Files.GetFile("logo");
            var legal = form.Files.GetFile("legalDocument");
            var identity = form.Files.GetFile("identityDocument");
            if (name is not { Length: > 0 and <= 160 }
                || contact is not { Length: > 0 and <= 120 }
                || !StartupMobileVerification.IsMobile(mobile)
                || email is not { Length: > 0 and <= 254 }
                || !System.Net.Mail.MailAddress.TryCreate(email, out var address)
                || address.Address != email
                || description is not { Length: > 0 and <= 4000 }
                || team is not { Length: > 0 and <= 4000 }
                || product is not { Length: > 0 and <= 4000 }
                || audience is not { Length: > 0 and <= 200 }
                || pitchDeck is null || pitchDeck.Length is < 5 or > maxDocumentSize
                || (nationalId.Length != 0 && !System.Text.RegularExpressions.Regex.IsMatch(nationalId, @"\A[0-9]{10}\z"))
                || logo is { Length: < 1 or > 5 * 1024 * 1024 }
                || legal is { Length: < 1 or > 4 * 1024 * 1024 }
                || identity is { Length: < 1 or > 4 * 1024 * 1024 }
                || form.Files.Count != 1 + (logo is null ? 0 : 1) + (legal is null ? 0 : 1) + (identity is null ? 0 : 1))
                return Results.BadRequest(new { code = "invalid_startup_application" });

            var document = await ReadFileAsync(pitchDeck, ct);
            if (document is null || !document.AsSpan().StartsWith("%PDF-"u8))
                return Results.BadRequest(new { code = "invalid_pitch_deck" });

            var logoContent = await ReadFileAsync(logo, ct);
            var legalContent = await ReadFileAsync(legal, ct);
            var identityContent = await ReadFileAsync(identity, ct);
            if ((logoContent is not null && !IsImage(logoContent) && !IsSvg(logoContent))
                || !IsSupportingDocument(legalContent) || !IsSupportingDocument(identityContent))
                return Results.BadRequest(new { code = "invalid_startup_attachment" });

            var application = new StartupApplication
            {
                Name = name,
                ContactName = contact,
                Mobile = mobile,
                Email = email,
                Description = description,
                Team = team,
                Product = product,
                Audience = audience,
                PitchDeck = document,
                NationalId = nationalId.Length == 0 ? null : nationalId,
                Logo = logoContent,
                LegalDocument = legalContent,
                IdentityDocument = identityContent,
                TrackingCode = StartupTrackingCode.Create()
            };
            var submitted = false;
            if (verification.Enabled && !verification.TryReserve(mobile, form["mobileVerification"].ToString()))
                return Results.BadRequest(new { code = "mobile_verification_required" });
            try
            {
                db.StartupApplications.Add(application);
                db.OutboxMessages.Add(RegistrationSmsNotice.Create(application.Id, RegistrationSmsNotice.Submitted));
                // The database unique index is the authoritative concurrency guard.
                // Retry only a collision on that exact index, never other failures.
                var indexName = db.Model.FindEntityType(typeof(StartupApplication))!
                    .GetIndexes().Single(index => index.Properties.Count == 1
                        && index.Properties[0].Name == nameof(StartupApplication.TrackingCode))
                    .GetDatabaseName();
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        await db.SaveChangesAsync(ct);
                        break;
                    }
                    catch (DbUpdateException error) when (error.InnerException is Npgsql.PostgresException pg
                        && pg.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation
                        && indexName is not null && pg.ConstraintName == indexName)
                    {
                        if (attempt >= 4)
                            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                        application.TrackingCode = StartupTrackingCode.Create();
                    }
                }
                submitted = true;
            }
            finally
            {
                if (verification.Enabled) verification.Complete(mobile, submitted);
            }
            return Results.Created(
                $"/api/v1/public/startup-applications/{application.TrackingCode}",
                new { application.TrackingCode, application.Status });
        });

        registration.MapGet("/{trackingCode}", async Task<IResult> (
            string trackingCode, MoonDbContext db, CancellationToken ct) =>
        {
            var code = StartupTrackingCode.Normalize(trackingCode);
            if (!StartupTrackingCode.IsLegacyBearerCode(code)) return Results.NotFound();
            var result = await db.StartupApplications.AsNoTracking()
                .Where(application => application.TrackingCode == code)
                .Select(application => new { application.Status, application.SubmittedAtUtc })
                .SingleOrDefaultAsync(ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        // A ten-digit reference alone is never an authorization credential.
        // The existing SMS challenge must be verified for the submitted mobile.
        // Consume the proof even on a miss so it cannot enumerate references.
        registration.MapPost("/track", async Task<IResult> (
            TrackStartupApplicationRequest request, MoonDbContext db,
            StartupMobileVerification verification, CancellationToken ct) =>
        {
            var code = StartupTrackingCode.Normalize(request.TrackingCode);
            if (code is null || !StartupMobileVerification.IsMobile(request.Mobile))
                return Results.NotFound();
            if (!verification.Enabled) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            var mobile = request.Mobile!;
            if (!verification.TryReserve(mobile, request.MobileVerification ?? ""))
                return Results.BadRequest(new { code = "mobile_verification_required" });
            try
            {
                var result = await db.StartupApplications.AsNoTracking()
                    .Where(application => application.TrackingCode == code && application.Mobile == mobile)
                    .Select(application => new { application.Status, application.SubmittedAtUtc })
                    .SingleOrDefaultAsync(ct);
                return result is null ? Results.NotFound() : Results.Ok(result);
            }
            finally
            {
                verification.Complete(mobile, submitted: true);
            }
        });

        endpoints.MapGet("/api/v1/creative-house/startup-applications", async Task<IResult> (
            ClaimsPrincipal principal, IIdentitySyncService identity, MoonDbContext db,
            int? page, Guid? applicationId, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            await using var read = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(principal), ct);
            if (!await AinehWorkspaceAdmission.CanReadApplicationsAsync(db, principal, ct))
                return Results.Forbid();

            const int pageSize = 50;
            var pageIndex = Math.Clamp(page ?? 1, 1, int.MaxValue / pageSize) - 1;
            var query = db.StartupApplications.AsNoTracking();
            if (applicationId.HasValue)
            {
                query = query.Where(application => application.Id == applicationId.Value);
                pageIndex = 0;
            }
            var applications = await query
                .OrderByDescending(application => application.SubmittedAtUtc)
                .ThenBy(application => application.Id)
                .Skip(pageIndex * pageSize)
                .Take(pageSize)
                .Select(application => new
                {
                    application.Id,
                    application.Name,
                    application.ContactName,
                    application.Mobile,
                    application.Email,
                    application.Description,
                    application.Team,
                    application.Product,
                    application.Audience,
                    HasPitchDeck = application.PitchDeck != null,
                    application.NationalId,
                    HasLogo = application.Logo != null,
                    HasLegalDocument = application.LegalDocument != null,
                    HasIdentityDocument = application.IdentityDocument != null,
                    application.Status,
                    application.RejectionReason,
                    application.SubmittedAtUtc
                })
                .ToListAsync(ct);
            return Results.Ok(applications);
        }).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/startup-applications/{id:guid}/pitch-deck", async Task<IResult> (
            Guid id, ClaimsPrincipal principal, IIdentitySyncService identity, MoonDbContext db, CancellationToken ct) =>
        {
            await using var read = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(principal), ct);
            if (!await AinehWorkspaceAdmission.CanReadApplicationsAsync(db, principal, ct))
                return Results.Forbid();

            var content = await db.StartupApplications.AsNoTracking()
                .Where(application => application.Id == id)
                .Select(application => application.PitchDeck)
                .SingleOrDefaultAsync(ct);
            return content is null ? Results.NotFound() : Results.File(content, "application/pdf", "pitch-deck.pdf");
        }).RequireAuthorization();

        endpoints.MapGet("/api/v1/creative-house/startup-applications/{id:guid}/attachments/{kind}", async Task<IResult> (
            Guid id, string kind, ClaimsPrincipal principal, IIdentitySyncService identity, MoonDbContext db, CancellationToken ct) =>
        {
            await using var read = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(principal), ct);
            if (!await AinehWorkspaceAdmission.CanReadApplicationsAsync(db, principal, ct))
                return Results.Forbid();

            var application = db.StartupApplications.AsNoTracking().Where(item => item.Id == id);
            var query = kind switch
            {
                "logo" => application.Select(item => item.Logo),
                "legalDocument" => application.Select(item => item.LegalDocument),
                "identityDocument" => application.Select(item => item.IdentityDocument),
                _ => null
            };
            var content = query is null ? null : await query.SingleOrDefaultAsync(ct);
            if (content is null) return Results.NotFound();

            var extension = content.AsSpan().StartsWith("%PDF-"u8) ? "pdf"
                : content.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47 }) ? "png"
                : IsImage(content) ? "jpg" : "svg";
            return Results.File(content, "application/octet-stream", $"{kind}.{extension}");
        }).RequireAuthorization();

        endpoints.MapPost("/api/v1/creative-house/startup-applications/{id:guid}/approve", ApproveAsync)
            .RequireAuthorization();
        endpoints.MapPost("/api/v1/creative-house/startup-applications/{id:guid}/reject", RejectAsync)
            .RequireAuthorization();
    }

    public static async Task<IResult> ApproveAsync(Guid id, ApproveStartupApplicationRequest request,
        ClaimsPrincipal principal, HttpContext context, IIdentitySyncService identity, MoonDbContext db,
        IAuditWriter audit, KeycloakAccountClient keycloak, CancellationToken ct)
    {
        var actor = await identity.GetCurrentAsync(principal, ct);
        var expectedRole = AinehWorkspaceAdmission.UsesStagedRole(principal)
            ? AccountRoleContract.CreativeHouseManager : SystemRoles.ProductOwner;
        if (actor is not { IsActive: true } || actor.ExternalSubject != principal.FindFirstValue("sub")
            || !AinehWorkspaceAdmission.HasProjectRole(principal)
            || !actor.IdentityRoles.Contains(expectedRole, StringComparer.Ordinal)
            || !actor.Memberships.Any(m => m.OrganizationType == "creative_house" && m.RoleCode == expectedRole))
            return Results.Forbid();

        if (!request.ConfirmReview)
            return Results.BadRequest(new { code = "explicit_review_required" });

        string activationSubject;
        Guid organizationId;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            if (!(await new AccountApprovalAdmission(db).AuthorizeAsync(principal,
                AccountApprovalTarget.StartupRepresentative, null, ct)).Allowed)
                return Results.Forbid();
            var application = (await db.StartupApplications
                .FromSqlInterpolated($"SELECT * FROM moon.startup_applications WHERE \"Id\" = {id} FOR UPDATE")
                .ToListAsync(ct)).SingleOrDefault();
            if (application is null) return Results.NotFound();
            if (application.Status == "approved") return Results.NoContent();
            if (application.Status == "pending_activation")
            {
                if (application.ActivationSubject is not { } subject || application.ActivatedOrganizationId is not { } orgId)
                    return Results.Conflict(new { code = "activation_lineage_conflict" });
                activationSubject = subject;
                organizationId = orgId;
            }
            else
            {
                if (application.Status != "pending_review" || application.ActivationSubject is not null
                    || application.ActivatedOrganizationId is not null) return Results.Conflict();
                var role = await db.Roles.SingleAsync(item => item.Id == SystemRoles.StartupId && item.Code == SystemRoles.Startup, ct);
                var names = application.ContactName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (names.Length != 2) return Results.BadRequest(new { code = "full_name_required" });
                var createdSubject = await keycloak.CreateSmsOnlyDisabledAsync(application.Mobile, names[0], names[1],
                    application.Email, ct);
                if (createdSubject is null) return Results.Conflict(new { code = "account_exists_or_pending" });
                var organization = new Organization { Name = application.Name, Type = "startup", Status = "pending_activation" };
                var user = new AppUser { ExternalSubject = createdSubject, DisplayName = application.ContactName, IsActive = false };
                db.Organizations.Add(organization);
                db.Users.Add(user);
                db.Memberships.Add(new Membership
                {
                    OrganizationId = organization.Id, UserId = user.Id, RoleId = role.Id, IsActive = false
                });
                application.ActivationSubject = activationSubject = createdSubject;
                application.ActivatedOrganizationId = organizationId = organization.Id;
                application.Status = "pending_activation";
                await audit.AppendAsync(new AuditWriteRequest(actor.ExternalSubject, "startup_application.approval_requested",
                    "startup_application", id.ToString("D"), context.TraceIdentifier, OrganizationId: organizationId.ToString("D")), ct);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }

        // Even when Keycloak enable succeeds but acknowledgement is lost, the
        // persisted Moon user, membership and organization stay disabled.
        db.ChangeTracker.Clear();
        await using var finish = await db.Database.BeginTransactionAsync(ct);
        // Re-authorize after the durable pending-activation boundary, including retries.
        if (!(await new AccountApprovalAdmission(db).AuthorizeAsync(principal,
            AccountApprovalTarget.StartupRepresentative, null, ct)).Allowed)
            return Results.Forbid();
        var current = (await db.StartupApplications
            .FromSqlInterpolated($"SELECT * FROM moon.startup_applications WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
        if (current is null || current.ActivationSubject != activationSubject || current.ActivatedOrganizationId != organizationId)
            return Results.Conflict(new { code = "activation_lineage_conflict" });
        if (current.Status == "approved") return Results.NoContent();
        if (current.Status != "pending_activation") return Results.Conflict();
        var pendingUser = (await db.Users.FromSqlInterpolated(
            $"SELECT * FROM moon.users WHERE \"ExternalSubject\" = {activationSubject} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        var pendingOrganization = (await db.Organizations.FromSqlInterpolated(
            $"SELECT * FROM moon.organizations WHERE \"Id\" = {organizationId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        if (pendingUser is null || pendingUser.IsActive || pendingOrganization is null
            || pendingOrganization.Type != "startup" || pendingOrganization.Status != "pending_activation")
            return Results.Conflict(new { code = "activation_lineage_conflict" });
        var membership = (await db.Memberships.FromSqlInterpolated(
            $"SELECT * FROM moon.memberships WHERE \"UserId\" = {pendingUser.Id} AND \"OrganizationId\" = {organizationId} AND \"RoleId\" = {SystemRoles.StartupId} FOR UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
        if (membership is null || membership.IsActive || await db.Memberships.AsNoTracking().AnyAsync(x =>
            x.OrganizationId == organizationId && x.Id != membership.Id && x.IsActive, ct))
            return Results.Conflict(new { code = "activation_lineage_conflict" });

        if (!await keycloak.ActivateRepresentativeAsync(activationSubject, current.Mobile,
            AccountApprovalTarget.StartupRepresentative, ct))
            return Results.Conflict(new { code = "activation_role_verification_failed" });
        pendingUser.IsActive = true;
        pendingOrganization.Status = "active";
        membership.IsActive = true;
        current.Status = "approved";
        db.OutboxMessages.Add(RegistrationSmsNotice.Create(id, RegistrationSmsNotice.Approved));
        await audit.AppendAsync(new AuditWriteRequest(actor.ExternalSubject, "startup_application.account_activated",
            "startup_application", id.ToString("D"), context.TraceIdentifier, OrganizationId: organizationId.ToString("D")), ct);
        await db.SaveChangesAsync(ct);
        await finish.CommitAsync(ct);
        return Results.NoContent();
    }


    public static async Task<IResult> RejectAsync(Guid id, RejectStartupApplicationRequest request,
        ClaimsPrincipal principal, HttpContext context, IIdentitySyncService identity, MoonDbContext db,
        IAuditWriter audit, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var actor = await identity.GetCurrentAsync(principal, ct);
        var expectedRole = AinehWorkspaceAdmission.UsesStagedRole(principal)
            ? AccountRoleContract.CreativeHouseManager : SystemRoles.ProductOwner;
        if (actor is not { IsActive: true } || actor.ExternalSubject != principal.FindFirstValue("sub")
            || !AinehWorkspaceAdmission.HasProjectRole(principal)
            || !actor.IdentityRoles.Contains(expectedRole, StringComparer.Ordinal)
            || !actor.Memberships.Any(m => m.OrganizationType == "creative_house" && m.RoleCode == expectedRole))
            return Results.Forbid();
        if (!request.ConfirmReview)
            return Results.BadRequest(new { code = "explicit_review_required" });
        var selected = StartupRejectionReasons.FromCode(request.Reason);
        if (id == Guid.Empty || request.CommandId == Guid.Empty || selected is null)
            return Results.BadRequest(new { code = "invalid_rejection_request" });
        var reason = selected.Label;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!(await new AccountApprovalAdmission(db).AuthorizeAsync(principal,
            AccountApprovalTarget.StartupRepresentative, null, ct)).Allowed)
            return Results.Forbid();
        var application = (await db.StartupApplications
            .FromSqlInterpolated($"SELECT * FROM moon.startup_applications WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
        if (application is null) return Results.NotFound();
        var correlation = $"startup-reject:{id:D}:{request.CommandId:D}";
        var prior = await db.AuditEvents.AsNoTracking().Where(item => item.CorrelationId == correlation).ToListAsync(ct);
        if (prior.Count > 0)
        {
            if (prior.Count == 1 && prior[0].Action == "startup_application.rejected"
                && prior[0].SubjectType == "startup_application" && prior[0].SubjectId == id.ToString("D")
                && prior[0].ActorSubject == actor.ExternalSubject
                && application.Status == "rejected" && application.RejectionReason == reason)
            {
                await transaction.CommitAsync(ct);
                return Results.NoContent();
            }
            return Results.Conflict(new { code = "command_already_recorded" });
        }
        if (application.Status != "pending_review" || application.ActivationSubject is not null
            || application.ActivatedOrganizationId is not null)
            return Results.Conflict(new { code = "rejection_not_allowed" });
        application.Status = "rejected";
        application.RejectionReason = reason;
        db.OutboxMessages.Add(RegistrationSmsNotice.Create(id, RegistrationSmsNotice.Rejected));
        await audit.AppendAsync(new AuditWriteRequest(actor.ExternalSubject, "startup_application.rejected",
            "startup_application", id.ToString("D"), correlation,
            BeforeJson: System.Text.Json.JsonSerializer.Serialize(new { Status = "pending_review" }),
            AfterJson: System.Text.Json.JsonSerializer.Serialize(new { Status = "rejected", RejectionReason = reason, RejectionReasonCode = selected.Code }),
            IpAddress: context.Connection.RemoteIpAddress?.ToString()), ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<byte[]?> ReadFileAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null) return null;
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static bool IsImage(byte[] file) =>
        file.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })
        || file.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff });

    private static bool IsSvg(byte[] file)
    {
        try
        {
            using var stream = new MemoryStream(file);
            using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            });
            return reader.MoveToContent() == System.Xml.XmlNodeType.Element
                && reader.LocalName == "svg" && reader.NamespaceURI == "http://www.w3.org/2000/svg";
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    private static bool IsSupportingDocument(byte[]? file) =>
        file is null || IsImage(file) || file.AsSpan().StartsWith("%PDF-"u8);

}
