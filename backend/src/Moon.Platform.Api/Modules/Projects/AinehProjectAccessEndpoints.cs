using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehProjectAccess(bool ProductOwnerRole, bool ActiveAinehProductOwnerMembership, bool CanReadProjectWorkspaces);

public static class AinehProjectAccessEndpoints
{
    public static async Task<IResult> ReadAsync(ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject))
            return Results.Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var role = caller.HasClaim("roles", SystemRoles.ProductOwner) && caller.IsInRole(SystemRoles.ProductOwner);
        var membership = await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehProjectAccess(role, membership, role && membership));
    }
}
