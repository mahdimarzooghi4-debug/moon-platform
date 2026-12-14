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
        var subject = principal.FindFirstValue("sub");
        // The signed role AND current persisted membership must agree. No global
        // administrator bypass, default pilot mapping or browser-supplied scope.
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.Supervisor))
            return Results.Forbid();

        var contexts = await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join organization in db.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && organization.Status == "active"
                && (organization.Type == "supervisor" || organization.Type == "emdad")
                && role.Id == SystemRoles.SupervisorId && role.Code == SystemRoles.Supervisor
            orderby organization.Name, organization.Id
            select new OrganizationPanelContext(organization.Id, organization.Name))
            .ToListAsync(ct);
        return contexts.Count == 0 ? Results.Forbid() : Results.Ok(contexts);
    }
}
