using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed class InternalUserRequest
{
    public Guid Id { get; init; }
    public string Panel { get; init; } = "";
    public Guid? OrganizationId { get; init; }
    public string Mobile { get; init; } = "";
    public string DefinedBy { get; init; } = "";
    public DateTimeOffset DefinedAtUtc { get; init; }
    public Guid? ApprovalCommandId { get; private set; }
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAtUtc { get; private set; }

    public DateTimeOffset? ProvisioningStartedAtUtc { get; internal set; }
    public Guid? KeycloakSubject { get; internal set; }
    public DateTimeOffset? DisabledAccountVerifiedAtUtc { get; internal set; }

    public Guid? ActivationUserId { get; internal set; }
    public DateTimeOffset? ActivatedAtUtc { get; internal set; }

    internal void Approve(Guid commandId, string subject, DateTimeOffset now)
    {
        ApprovalCommandId = commandId;
        ApprovedBy = subject;
        ApprovedAtUtc = now;
    }
}

public sealed record DefineInternalUser(Guid CommandId, string? Mobile);
public sealed record ApproveInternalUser(Guid CommandId);
public sealed record InternalUserRequestView(Guid Id, string Mobile, string State,
    DateTimeOffset DefinedAtUtc, DateTimeOffset? ApprovedAtUtc);

public interface IInternalUserAccountCreation
{
    Task<Guid?> CreateDisabledInternalUserAsync(string mobile, CancellationToken ct);
    Task<bool> IsDisabledInternalUserAsync(Guid subject, string mobile, CancellationToken ct);
    Task<bool> ActivateInternalUserAsync(Guid subject, string mobile, AccountApprovalTarget target, CancellationToken ct);
}

public static class InternalUserRequestEndpoints
{
    public static void MapInternalUserRequestEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/panel-access/{panel}/internal-user-requests").RequireAuthorization();
        group.MapGet("/", ListAsync);
        group.MapPost("/", DefineAsync);
        group.MapPost("/{id:guid}/approve", ApproveAsync);
        group.MapPost("/{id:guid}/provision-disabled",
            (string panel, Guid? organizationId, Guid id, ClaimsPrincipal caller, HttpContext http,
                MoonDbContext db, KeycloakAccountClient keycloak, CancellationToken ct) =>
                ProvisionDisabledAsync(panel, organizationId, id, caller, http, db, keycloak, ct));
        group.MapPost("/{id:guid}/activate",
            (string panel, Guid? organizationId, Guid id, ClaimsPrincipal caller, HttpContext http,
                MoonDbContext db, KeycloakAccountClient keycloak, CancellationToken ct) =>
                ActivateAsync(panel, organizationId, id, caller, http, db, keycloak, ct));
    }

    private static AccountApprovalTarget? Target(string panel) => panel switch
    {
        "moon" => AccountApprovalTarget.InternalMoonUser,
        "aineh" => AccountApprovalTarget.InternalCreativeHouseUser,
        "organization" => AccountApprovalTarget.InternalOrganizationUser,
        _ => null
    };

    private static async Task<string?> ManagerAsync(string panel, Guid? organizationId,
        ClaimsPrincipal caller, MoonDbContext db, CancellationToken ct)
    {
        if (Target(panel) is not AccountApprovalTarget target) return null;
        var subjects = caller.FindAll("sub").Select(c => c.Value).ToArray();
        if (subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]) || subjects[0].Length > 200)
            return null;
        var admission = await new AccountApprovalAdmission(db).AuthorizeAsync(caller, target, organizationId, ct);
        if (!admission.Allowed) return null;
        if (panel == "aineh" && await db.Organizations.CountAsync(o => o.Type == "creative_house", ct) != 1)
            return null;
        return subjects[0];
    }

    private static IQueryable<InternalUserRequest> InScope(MoonDbContext db, string panel, Guid? organizationId) =>
        db.InternalUserRequests.Where(r => r.Panel == panel && r.OrganizationId == organizationId);

    private static Task LockWritesAsync(MoonDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('moon.internal-user-request.write', 0))", ct);

    private static InternalUserRequestView View(InternalUserRequest row) =>
        new(row.Id, row.Mobile, State(row), row.DefinedAtUtc, row.ApprovedAtUtc);

    private static string State(InternalUserRequest row)
    {
        if (row.ActivatedAtUtc is not null) return "active";
        if (row.ActivationUserId is not null) return "activation_pending";
        if (row.ApprovalCommandId is null) return "defined";
        if (row.ProvisioningStartedAtUtc is null) return "approved_pending_provisioning";
        if (row.KeycloakSubject is null) return "creation_unconfirmed";
        return row.DisabledAccountVerifiedAtUtc is null ? "disabled_account_pending_verification" : "disabled_account_verified";
    }

    public static async Task<IResult> ListAsync(string panel, Guid? organizationId, int? page,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (page is < 1 or > 10000) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is null) return Results.Forbid();
        const int pageSize = 30;
        var rows = await InScope(db, panel, organizationId).AsNoTracking()
            .OrderByDescending(r => r.DefinedAtUtc).ThenBy(r => r.Id)
            .Skip(((page ?? 1) - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { items = rows.Take(pageSize).Select(View).ToArray(), hasNextPage = rows.Count > pageSize });
    }

    public static async Task<IResult> DefineAsync(string panel, Guid? organizationId, DefineInternalUser input,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var mobile = KeycloakAccountClient.NormalizeMobile(input.Mobile);
        if (input.CommandId == Guid.Empty || mobile is null) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string subject) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var existing = await db.InternalUserRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == input.CommandId, ct);
        if (existing is not null)
        {
            if (existing.Panel != panel || existing.OrganizationId != organizationId ||
                existing.DefinedBy != subject || existing.Mobile != mobile) return Results.Conflict();
            return Results.Ok(View(existing));
        }
        if (await db.InternalUserRequests.AnyAsync(r => r.Mobile == mobile, ct)) return Results.Conflict();
        var row = new InternalUserRequest
        {
            Id = input.CommandId,
            Panel = panel,
            OrganizationId = organizationId,
            Mobile = mobile,
            DefinedBy = subject,
            DefinedAtUtc = DateTimeOffset.UtcNow
        };
        db.InternalUserRequests.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }

    public static async Task<IResult> ApproveAsync(string panel, Guid? organizationId, Guid id, ApproveInternalUser input,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (input.CommandId == Guid.Empty || id == Guid.Empty) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string subject) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var row = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (row is null) return Results.NotFound();
        if (row.ApprovalCommandId is not null)
            return row.ApprovalCommandId == input.CommandId && row.ApprovedBy == subject
                ? Results.Ok(View(row)) : Results.Conflict();
        if (await db.InternalUserRequests.AnyAsync(r => r.ApprovalCommandId == input.CommandId, ct))
            return Results.Conflict();
        row.Approve(input.CommandId, subject, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(View(row));
    }

    public static async Task<IResult> ProvisionDisabledAsync(string panel, Guid? organizationId, Guid id,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, IInternalUserAccountCreation provider,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty) return Results.BadRequest();

        InternalUserRequest row;
        bool startCreation;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string manager) return Results.Forbid();
            await LockWritesAsync(db, ct);
            var current = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
            if (current is null) return Results.NotFound();
            if (current.ApprovalCommandId is null || current.ApprovedBy != manager) return Results.Conflict();

            if (current.ActivationUserId is not null) return Results.Conflict(View(current));
            row = current;
            startCreation = row.ProvisioningStartedAtUtc is null;
            if (startCreation)
            {
                row.ProvisioningStartedAtUtc = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }

        try
        {
            if (startCreation)
            {
                var created = await provider.CreateDisabledInternalUserAsync(row.Mobile, ct);
                if (created is null || created == Guid.Empty) return Results.Conflict(View(row));

                // Keep the exact creation receipt even if the request was cancelled
                // after the provider responded. No account or role is enabled here.
                row.KeycloakSubject = created;
                await db.SaveChangesAsync(CancellationToken.None);
            }
            if (row.KeycloakSubject is not Guid subject) return Results.Conflict(View(row));
            if (!await provider.IsDisabledInternalUserAsync(subject, row.Mobile, ct))
                return Results.Conflict(View(row));

            row.DisabledAccountVerifiedAtUtc ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(View(row));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    public static async Task<IResult> ActivateAsync(string panel, Guid? organizationId, Guid id,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db, IInternalUserAccountCreation provider,
        CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (id == Guid.Empty || Target(panel) is not AccountApprovalTarget target) return Results.BadRequest();

        Guid providerSubject;
        Guid userId;
        string mobile;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string manager) return Results.Forbid();
            await LockWritesAsync(db, ct);
            var row = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
            if (row is null) return Results.NotFound();
            if (row.ApprovedBy != manager || row.DisabledAccountVerifiedAtUtc is null ||
                row.KeycloakSubject is not Guid subject) return Results.Conflict(View(row));
            if (row.ActivatedAtUtc is not null) return Results.Ok(View(row));

            var externalSubject = subject.ToString("D");
            var user = await db.Users.SingleOrDefaultAsync(u => u.ExternalSubject == externalSubject, ct);
            if (row.ActivationUserId is null)
            {
                if (user is not null) return Results.Conflict(View(row));
                user = new AppUser { ExternalSubject = externalSubject, IsActive = false };
                db.Users.Add(user);
                row.ActivationUserId = user.Id;
                await db.SaveChangesAsync(ct);
            }
            else if (user is null || user.Id != row.ActivationUserId || user.IsActive ||
                await db.Memberships.AnyAsync(m => m.UserId == user.Id, ct))
            {
                return Results.Conflict(View(row));
            }

            providerSubject = subject;
            userId = user.Id;
            mobile = row.Mobile;
            await tx.CommitAsync(ct);
        }

        try
        {
            if (!await provider.ActivateInternalUserAsync(providerSubject, mobile, target, ct))
                return Results.Conflict();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Recheck authority after the external write, and read fresh account
        // state after releasing the first transaction and its locks.
        db.ChangeTracker.Clear();
        await using var final = await db.Database.BeginTransactionAsync(ct);
        if (await ManagerAsync(panel, organizationId, caller, db, ct) is not string approver) return Results.Forbid();
        await LockWritesAsync(db, ct);
        var current = await InScope(db, panel, organizationId).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (current is null || current.ApprovedBy != approver || current.ActivationUserId != userId ||
            current.KeycloakSubject != providerSubject || current.Mobile != mobile) return Results.Conflict();
        if (current.ActivatedAtUtc is not null) return Results.Ok(View(current));

        var pending = await db.Users.SingleOrDefaultAsync(u => u.Id == userId &&
            u.ExternalSubject == providerSubject.ToString("D"), ct);
        if (pending is null || pending.IsActive || await db.Memberships.AnyAsync(m => m.UserId == userId, ct))
            return Results.Conflict(View(current));
        var definition = AccountRoleContract.ResolveApprovalTarget(target)!;
        var roleId = target switch
        {
            AccountApprovalTarget.InternalCreativeHouseUser => SystemRoles.CreativeHouseUserId,
            AccountApprovalTarget.InternalOrganizationUser => SystemRoles.OrganizationUserId,
            _ => SystemRoles.MoonInternalUserId
        };
        if (!await db.Roles.AnyAsync(r => r.Id == roleId && r.Code == definition.RoleCode, ct))
            return Results.Conflict(View(current));

        if (organizationId is Guid org)
            db.Memberships.Add(new Membership { UserId = userId, OrganizationId = org, RoleId = roleId });

        pending.IsActive = true;
        current.ActivatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await final.CommitAsync(ct);
        return Results.Ok(View(current));
    }
}
