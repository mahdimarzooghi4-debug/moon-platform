using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Identity;

// Only the explicitly reconciled Aineh workspaces use this gate. Do not
// broaden the legacy publisher/evaluation/execution policies globally.
public static class AinehWorkspaceAdmission
{
    public const string Policy = "aineh.workspace";
    private static string[] Roles(ClaimsPrincipal caller) => caller.FindAll("roles").Select(x => x.Value).ToArray();
    public static bool UsesStagedRole(ClaimsPrincipal caller) => Roles(caller).Any(AccountRoleContract.IsStagedRole);
    public static bool IsWorker(ClaimsPrincipal caller) =>
        caller.Identity?.IsAuthenticated==true && AccountRoleContract.MatchesBusinessRole(
            GovernedAccountKind.InternalCreativeHouseUser,Roles(caller));
    public static bool HasProjectRole(ClaimsPrincipal caller) =>
        caller.Identity?.IsAuthenticated == true && (UsesStagedRole(caller)
            ? AccountRoleContract.MatchesBusinessRole(GovernedAccountKind.CreativeHouseManager, Roles(caller)) || IsWorker(caller)
            : caller.HasClaim("roles", SystemRoles.ProductOwner));

    // Staged admission locks current authority, so avoid a REPEATABLE READ
    // snapshot pinned before waiting on a concurrent revocation. Keep legacy
    // read snapshot semantics until controlled migration.
    public static System.Data.IsolationLevel ReadIsolation(ClaimsPrincipal caller) =>
        UsesStagedRole(caller) ? System.Data.IsolationLevel.ReadCommitted : System.Data.IsolationLevel.RepeatableRead;

    private static string? Subject(ClaimsPrincipal caller)
    {
        if (caller.Identity?.IsAuthenticated != true) return null;
        var subjects = caller.FindAll("sub").Select(x => x.Value).ToArray();
        return subjects.Length == 1 && !string.IsNullOrWhiteSpace(subjects[0]) && subjects[0].Length <= 200
            ? subjects[0] : null;
    }

    private static Task<bool> HasStagedMembershipAsync(MoonDbContext db, string subject, CancellationToken ct) =>
        (from u in db.Users.AsNoTracking()
         join m in db.Memberships.AsNoTracking() on u.Id equals m.UserId
         where u.ExternalSubject == subject && m.IsActive &&
            (m.RoleId == SystemRoles.CreativeHouseManagerId || m.RoleId == SystemRoles.OrganizationManagerId
            || m.RoleId == SystemRoles.CreativeHouseUserId || m.RoleId == SystemRoles.OrganizationUserId
            || m.RoleId == SystemRoles.MoonInternalUserId)
         select m.Id).AnyAsync(ct);

    public static async Task<bool> CanReadProjectsAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct)
    {
        if (IsWorker(caller) || !HasProjectRole(caller) || Subject(caller) is not string subject) return false;
        if (UsesStagedRole(caller))
        {
            // No implicit manager grant from a role or membership. The common
            // core checks accepted designation, exact membership and revocation.
            await using var tx = db.Database.CurrentTransaction is null
                ? await db.Database.BeginTransactionAsync(ct) : null;
            var allowed = await new ScopedCapabilityService(db).AuthorizeAinehPrincipalAsync(caller, ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return allowed;
        }
        return !await HasStagedMembershipAsync(db, subject, ct)
            && await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db, subject, ct);
    }

    // Only the two explicitly mapped project workspaces accept workers.
    // Other reads (startup applications, history, dashboard) remain unchanged.
    public static Task<bool> CanReadProjectReviewAsync(MoonDbContext db,ClaimsPrincipal caller,CancellationToken ct)
        => CanReadMappedWorkspaceAsync(db,caller,["project.approve_assign","project.reject"],ct);
    public static Task<bool> CanReadProjectFollowupAsync(MoonDbContext db,ClaimsPrincipal caller,CancellationToken ct)
        => CanReadMappedWorkspaceAsync(db,caller,["project.start.authorize","project.stop","stage.performance.approve",
            "stage.report.review","project.final_report.approve","project.revise"],ct);
    private static async Task<bool> CanReadMappedWorkspaceAsync(MoonDbContext db,ClaimsPrincipal caller,string[] operations,CancellationToken ct)
    {
        if(!IsWorker(caller))return await CanReadProjectsAsync(db,caller,ct);
        await using var tx=db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct):null;
        var service=new ScopedCapabilityService(db);
        foreach(var operation in operations)
        {
            if(await service.AuthorizeAinehAsync(caller,operation,ct))
            {
                if(tx is not null)await tx.CommitAsync(ct);
                return true;
            }
        }
        return false;
    }

    public static async Task<bool> CanReadApplicationsAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct)
    {
        if (Subject(caller) is not string subject) return false;
        if (UsesStagedRole(caller)) return await CanReadProjectsAsync(db, caller, ct);
        if (await HasStagedMembershipAsync(db, subject, ct)) return false;
        // Preserve the approved existing applications-only membership boundary.
        return await (from u in db.Users.AsNoTracking()
            join m in db.Memberships.AsNoTracking() on u.Id equals m.UserId
            join o in db.Organizations.AsNoTracking() on m.OrganizationId equals o.Id
            join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where u.ExternalSubject == subject && u.IsActive && m.IsActive
                && o.Type == "creative_house" && o.Status == "active"
                && ((r.Id == SystemRoles.ProductOwnerId && r.Code == SystemRoles.ProductOwner)
                    || (r.Id == SystemRoles.EvaluatorId && r.Code == SystemRoles.Evaluator))
            select m.Id).AnyAsync(ct);
    }
}
