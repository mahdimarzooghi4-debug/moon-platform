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

public static class InternalUserRequestEndpoints
{
    public static void MapInternalUserRequestEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/panel-access/{panel}/internal-user-requests").RequireAuthorization();
        group.MapGet("/", ListAsync);
        group.MapPost("/", DefineAsync);
        group.MapPost("/{id:guid}/approve", ApproveAsync);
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
        new(row.Id, row.Mobile, row.ApprovalCommandId is null ? "defined" : "approved_pending_provisioning",
            row.DefinedAtUtc, row.ApprovedAtUtc);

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
}
