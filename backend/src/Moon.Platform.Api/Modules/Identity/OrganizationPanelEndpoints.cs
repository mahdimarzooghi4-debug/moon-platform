using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record OrganizationPanelContext(Guid OrganizationId, string Name);

public static class OrganizationPanelEndpoints
{
    public static void MapOrganizationPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/contexts", ListAsync).RequireAuthorization();
    }

    public static async Task<IResult> ListAsync(ClaimsPrincipal principal, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var subjects = principal.FindAll("sub").Select(c => c.Value).ToArray();
        if (principal.Identity?.IsAuthenticated != true || subjects.Length != 1
            || string.IsNullOrWhiteSpace(subjects[0])) return Results.Forbid();
        var subject = subjects[0];
        var roles = principal.FindAll("roles").Select(c => c.Value).ToArray();
        var staged = roles.Any(AccountRoleContract.IsStagedRole);
        var roleId = staged ? SystemRoles.OrganizationManagerId : SystemRoles.SupervisorId;
        var roleCode = staged ? AccountRoleContract.OrganizationManager : SystemRoles.Supervisor;
        // The signed role AND current persisted membership must agree. No global
        // administrator bypass, default pilot mapping or browser-supplied scope.
        if (staged
            ? !AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.OrganizationManager, roles)
            : !roles.Contains(SystemRoles.Supervisor, StringComparer.Ordinal))
            return Results.Forbid();

        var contexts = await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join organization in db.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && organization.Status == "active"
                && (organization.Type == "supervisor" || organization.Type == "emdad")
                && role.Id == roleId && role.Code == roleCode
            orderby organization.Name, organization.Id
            select new OrganizationPanelContext(organization.Id, organization.Name))
            .ToListAsync(ct);
        return contexts.Count == 0 || (staged && contexts.Count != 1) ? Results.Forbid() : Results.Ok(contexts);
    }
}
