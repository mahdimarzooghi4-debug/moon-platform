using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record PanelDelegationMember(Guid UserId,string? DisplayName,bool Active);
public sealed record PanelDelegationPage(IReadOnlyList<PanelDelegationMember> Items,bool HasNextPage,string[] Operations);
public sealed record PanelDelegationPermission(Guid UserId,string Operation,int Revision,bool RecordedGrant);
public sealed record PanelDelegationChange(Guid TargetUserId,string Operation,bool Grant,int ExpectedRevision,Guid CommandId);

public static class PanelDelegationEndpoints
{
    private static readonly string[] AinehOperations=["startup.approve","project.approve_assign","project.reject","project.revise","project.reassign","project.start.authorize","project.advance.authorize","stage.performance.approve","stage.report.review","project.final_report.approve","project.stop"];
    private static readonly string[] OrganizationOperations=["organization.account.register","finance.receipt.verify","finance.payout.record","finance.correction.request","finance.settlement.record"];
    private const int PageSize=30;
    public static void MapPanelDelegationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group=endpoints.MapGroup("/api/v1/panel-access/{panel}/delegation").RequireAuthorization();
        group.MapGet("/members",ListAsync);
        group.MapGet("/permission",ReadAsync);
        group.MapPost("/permission",ChangeAsync);
    }
    private sealed record Scope(string Key,Guid Org,Guid RoleId,string RoleCode,string[] Operations);
    private static async Task<Scope?> ResolveAsync(string panel,Guid? organizationId,MoonDbContext db,CancellationToken ct)
    {
        if(panel=="aineh"&&organizationId is null)
        {
            var ids=await db.Organizations.AsNoTracking().Where(x=>x.Type=="creative_house").Select(x=>x.Id).Take(2).ToListAsync(ct);
            return ids.Count==1?new("aineh",ids[0],SystemRoles.ProductOwnerId,SystemRoles.ProductOwner,AinehOperations):null;
        }
        if(panel=="organization"&&organizationId is Guid id&&id!=Guid.Empty)
            return new(PrincipalDesignationHistory.OrganizationScope(id),id,SystemRoles.SupervisorId,SystemRoles.Supervisor,OrganizationOperations);
        return null;
    }
    private static async Task<bool> MayManage(Scope scope,ClaimsPrincipal caller,MoonDbContext db,CancellationToken ct)
        =>(await new ScopedCapabilityService(db).AuthorizeAsync(caller,scope.Key,scope.Org,PrincipalCapabilityBoundary.ManageSubordinateAccess,ct)).Allowed;
    private static IQueryable<PanelDelegationMember> Members(Scope scope,MoonDbContext db,Guid? exclude=null,Guid? target=null)
        =>from user in db.Users.AsNoTracking()
          join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
          join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
          where membership.OrganizationId==scope.Org&&
              ((role.Id==scope.RoleId&&role.Code==scope.RoleCode&&
                 (scope.Key!="aineh"||!db.Memberships.Any(m=>m.UserId==user.Id&&m.IsActive&&
                    (m.RoleId==SystemRoles.CreativeHouseManagerId||m.RoleId==SystemRoles.CreativeHouseUserId||
                     m.RoleId==SystemRoles.OrganizationManagerId||m.RoleId==SystemRoles.OrganizationUserId||
                     m.RoleId==SystemRoles.MoonInternalUserId))))||
               (scope.Key=="aineh"&&role.Id==SystemRoles.CreativeHouseUserId&&role.Code==AccountRoleContract.CreativeHouseUser&&
                !db.Memberships.Any(m=>m.UserId==user.Id&&m.IsActive&&m.Id!=membership.Id)))
              &&(!exclude.HasValue||user.Id!=exclude.Value)&&(!target.HasValue||user.Id==target.Value)
          orderby user.DisplayName,user.Id
          select new PanelDelegationMember(user.Id,user.DisplayName,user.IsActive&&membership.IsActive);
    // Exact staged Aineh workers only. Include inactive memberships for inventory,
    // but never infer internal-user identity from legacy product_owner/supervisor roles.
    internal static IQueryable<Guid> AinehWorkerUserIds(Guid organizationId,Guid principal,MoonDbContext db)
        =>from user in db.Users.AsNoTracking()
          join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
          join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
          where user.Id!=principal&&membership.OrganizationId==organizationId
            &&role.Id==SystemRoles.CreativeHouseUserId&&role.Code==AccountRoleContract.CreativeHouseUser
            &&db.Memberships.Count(m=>m.UserId==user.Id&&m.OrganizationId==organizationId
                &&m.RoleId==SystemRoles.CreativeHouseUserId)==1
            &&!db.Memberships.Any(m=>m.UserId==user.Id&&m.IsActive&&m.Id!=membership.Id)
          select user.Id;

    internal static IQueryable<PanelDelegationMember> AinehWorkers(Guid organizationId,Guid principal,Guid[] userIds,MoonDbContext db)
        =>from user in db.Users.AsNoTracking()
          join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
          join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
          where userIds.Contains(user.Id)&&user.Id!=principal&&membership.OrganizationId==organizationId
            &&role.Id==SystemRoles.CreativeHouseUserId&&role.Code==AccountRoleContract.CreativeHouseUser
            &&db.Memberships.Count(m=>m.UserId==user.Id&&m.OrganizationId==organizationId
                &&m.RoleId==SystemRoles.CreativeHouseUserId)==1
            &&!db.Memberships.Any(m=>m.UserId==user.Id&&m.IsActive&&m.Id!=membership.Id)
          orderby user.DisplayName,user.Id
          select new PanelDelegationMember(user.Id,user.DisplayName,user.IsActive&&membership.IsActive);

    public static async Task<IResult> ListAsync(string panel,Guid? organizationId,int? page,ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(page is <1 or >100000)return Results.BadRequest(new{code="invalid_page"});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var scope=await ResolveAsync(panel,organizationId,db,ct);
        if(scope is null||!await MayManage(scope,caller,db,ct))return Results.Forbid();
        var principal=await db.Users.AsNoTracking().Where(x=>x.ExternalSubject==caller.FindFirstValue("sub")).Select(x=>x.Id).SingleAsync(ct);
        var rows=await Members(scope,db,exclude:principal)
            .Skip(((page??1)-1)*PageSize).Take(PageSize+1).ToListAsync(ct);
        return Results.Ok(new PanelDelegationPage(rows.Take(PageSize).ToArray(),rows.Count>PageSize,scope.Operations));
    }
    public static async Task<IResult> ReadAsync(string panel,Guid? organizationId,Guid targetUserId,string operation,ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var scope=await ResolveAsync(panel,organizationId,db,ct);
        if(scope is null||!await MayManage(scope,caller,db,ct))return Results.Forbid();
        if(!scope.Operations.Contains(operation,StringComparer.Ordinal))return Results.BadRequest(new{code="invalid_operation"});
        var target=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==targetUserId,ct);
        if(target is null||target.ExternalSubject==caller.FindFirstValue("sub"))return Results.NotFound();
        var history=await db.DelegatedCapabilityEvents.AsNoTracking().Where(x=>x.ScopeKey==scope.Key&&x.TargetUserId==targetUserId&&x.Operation==operation)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        if(history.Count==0&&!await Members(scope,db,target:targetUserId).AnyAsync(ct))return Results.NotFound();
        try
        {
            if(history.Any(x=>x.TargetSubject!=target.ExternalSubject))throw new InvalidOperationException();
            var state=DelegatedCapabilityHistory.Replay(scope.Key,scope.Org,targetUserId,operation,history);
            return Results.Ok(new PanelDelegationPermission(targetUserId,operation,state.Revision,state.Granted));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="delegation_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="delegation_history_invalid"});}
    }
    public static async Task<IResult> ChangeAsync(string panel,Guid? organizationId,PanelDelegationChange input,ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var scope=await ResolveAsync(panel,organizationId,db,ct);
        if(scope is null)return Results.Forbid();
        if(!scope.Operations.Contains(input.Operation,StringComparer.Ordinal))return Results.BadRequest(new{code="invalid_operation"});
        // The service rechecks principal authority, target eligibility, lineage
        // and expected revision under the same locks as the actual mutation.
        var result=await new ScopedCapabilityService(db).SetAsync(caller,new(scope.Key,scope.Org,input.TargetUserId,
            input.Operation,input.Grant,input.ExpectedRevision,input.CommandId),ct);
        return result.Code switch
        {
            "applied"=>Results.Ok(new{result.Code,result.Revision}),
            "principal_required" or "authority_required" or "authority_interrupted" or "scope_membership_required" or "scope_unavailable"=>Results.Forbid(),
            "invalid_delegation_command" or "target_not_eligible"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
    }
}
