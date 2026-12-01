using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record AinehProjectAccess(bool ProductOwnerRole, bool ActiveAinehProductOwnerMembership, bool CanReadProjectWorkspaces,
    bool CreativeHouseManagerRole = false, bool EffectiveCreativeHouseManager = false, bool CanApproveStartupRepresentative = false,
    bool CanReadProjectReview = false, bool CanReadProjectFollowup = false);

public static class AinehProjectAccessEndpoints
{
    public static async Task<IResult> ReadAsync(ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = caller.FindFirstValue("sub");
        if (caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject))
            return Results.Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(AinehWorkspaceAdmission.ReadIsolation(caller), ct);
        var role = caller.HasClaim("roles", SystemRoles.ProductOwner) && caller.IsInRole(SystemRoles.ProductOwner);
        var membership = await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct);
        var canRead = await AinehWorkspaceAdmission.CanReadProjectsAsync(db, caller, ct);
        var managerRole = AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.CreativeHouseManager,
            caller.FindAll("roles").Select(c => c.Value));
        var approval = await new AccountApprovalAdmission(db).AuthorizeAsync(caller,
            AccountApprovalTarget.StartupRepresentative, null, ct);
        var review=await AinehWorkspaceAdmission.CanReadProjectReviewAsync(db,caller,ct);
        var followup=await AinehWorkspaceAdmission.CanReadProjectFollowupAsync(db,caller,ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new AinehProjectAccess(role, membership, canRead && (managerRole || role) || review || followup,
            managerRole, managerRole && canRead, approval.Allowed,review,followup));
    }
}
