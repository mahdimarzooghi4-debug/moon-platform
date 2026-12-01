using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

// No Keycloak mutation contract. A separately authorized provider operator
// must establish the exact new role; absence or uncertain readback blocks.
public interface IExistingAinehManagerRoleReadback : IMoonInternalRoleVerifier
{
    Task<bool> VerifyExistingAinehManagerRoleAsync(string subject, CancellationToken ct);
}

public sealed record ReconcileAinehManagerMembership(Guid OrganizationId, Guid UserId,
    Guid MembershipId, Guid CommandId);

public static class AinehManagerReconciliationEndpoints
{
    private const string Action = "identity.aineh.manager_membership_reconciled";
    public static void MapAinehManagerReconciliationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/admin/aineh-manager-reconciliation",
            (ReconcileAinehManagerMembership input, ClaimsPrincipal caller, HttpContext http,
                MoonDbContext db, KeycloakAccountClient keycloak, CancellationToken ct) =>
                ReconcileAsync(input, caller, http, db, keycloak, ct))
            .RequireAuthorization(AdminAccessPolicies.SystemAdmin);
    }

    // Narrow initial conversion only: explicit central command, exact existing
    // identity/membership, vacant Aineh history, no prior delegated lineage.
    // It does not appoint or accept a principal, grant any operation, create an
    // account, or write a Keycloak mapping. Historical cases fail closed.
    public static async Task<IResult> ReconcileAsync(ReconcileAinehManagerMembership input,
        ClaimsPrincipal caller, HttpContext http, MoonDbContext db,
        IExistingAinehManagerRoleReadback keycloak, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (input.OrganizationId == Guid.Empty || input.UserId == Guid.Empty ||
            input.MembershipId == Guid.Empty || input.CommandId == Guid.Empty)
            return Results.BadRequest(new { code = "invalid_reconciliation" });
        var subjects = caller.FindAll("sub").Select(x => x.Value).ToArray();
        if (caller.Identity?.IsAuthenticated != true || subjects.Length != 1 ||
            string.IsNullOrWhiteSpace(subjects[0]) || subjects[0].Length > 200)
            return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var approval = await new AccountApprovalAdmission(db).AuthorizeAsync(caller,
            AccountApprovalTarget.CreativeHouseManager, input.OrganizationId, ct);
        if (!approval.Allowed || !await keycloak.IsActiveMoonAdminAsync(subjects[0], ct))
            return Results.Forbid();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.principal:aineh"},0))", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.users WHERE \"Id\"={input.UserId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.memberships WHERE \"UserId\"={input.UserId} FOR UPDATE", ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u =>
            u.Id == input.UserId && u.IsActive, ct);
        var member = await db.Memberships.SingleOrDefaultAsync(m =>
            m.Id == input.MembershipId && m.UserId == input.UserId &&
            m.OrganizationId == input.OrganizationId && m.IsActive, ct);
        if (user is null || member is null || user.ExternalSubject == subjects[0] ||
            !Guid.TryParseExact(user.ExternalSubject, "D", out var subjectId) || subjectId == Guid.Empty)
            return Results.Conflict(new { code = "reconciliation_target_changed" });
        if (await db.Memberships.AsNoTracking().AnyAsync(m =>
            m.UserId == user.Id && m.Id != member.Id &&
            (m.IsActive || (m.OrganizationId == input.OrganizationId &&
                m.RoleId == SystemRoles.CreativeHouseManagerId)), ct))
            return Results.Conflict(new { code = "membership_ambiguous" });

        var correlation = input.CommandId.ToString("D");
        var old = await db.AuditEvents.AsNoTracking().Where(e => e.CorrelationId == correlation).ToListAsync(ct);
        var before = JsonSerializer.Serialize(new { userId = user.Id, roleId = SystemRoles.ProductOwnerId });
        var after = JsonSerializer.Serialize(new { userId = user.Id, roleId = SystemRoles.CreativeHouseManagerId });
        if (old.Count != 0)
        {
            // Exact actor/target/payload replay is read-only and re-authorized.
            if (old.Count == 1 && old[0].Action == Action && old[0].ActorSubject == subjects[0] &&
                old[0].SubjectType == "membership" && old[0].SubjectId == member.Id.ToString("D") &&
                old[0].OrganizationId == input.OrganizationId.ToString("D") &&
                old[0].BeforeJson == before && old[0].AfterJson == after &&
                member.RoleId == SystemRoles.CreativeHouseManagerId &&
                await keycloak.VerifyExistingAinehManagerRoleAsync(user.ExternalSubject, ct))
                return Results.Ok(new { code = "reconciliation_recorded", membershipId = member.Id });
            return Results.Conflict(new { code = "reconciliation_command_conflict" });
        }
        if (member.RoleId != SystemRoles.ProductOwnerId ||
            !await db.Roles.AsNoTracking().AnyAsync(r => r.Id == SystemRoles.ProductOwnerId &&
                r.Code == SystemRoles.ProductOwner, ct) ||
            !await db.Roles.AsNoTracking().AnyAsync(r => r.Id == SystemRoles.CreativeHouseManagerId &&
                r.Code == AccountRoleContract.CreativeHouseManager, ct))
            return Results.Conflict(new { code = "role_reconciliation_required" });
        if (await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(e => e.ScopeKey == "aineh", ct) ||
            await db.DelegatedCapabilityEvents.AsNoTracking().AnyAsync(e => e.ScopeKey == "aineh", ct))
            return Results.Conflict(new { code = "historical_authority_requires_review" });
        if (!await keycloak.VerifyExistingAinehManagerRoleAsync(user.ExternalSubject, ct))
            return Results.Conflict(new { code = "new_realm_role_not_verified" });

        // Preserve the actual membership ID, user, scope and audit lineage.
        // Old role/token cannot authorize the converted membership.
        member.RoleId = SystemRoles.CreativeHouseManagerId;
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subjects[0], Action,
            "membership", member.Id.ToString("D"), correlation,
            OrganizationId: input.OrganizationId.ToString("D"), BeforeJson: before, AfterJson: after), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { code = "reconciliation_recorded", membershipId = member.Id });
    }
}
