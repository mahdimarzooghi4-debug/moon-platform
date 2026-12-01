using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record MoonDelegationView(Guid UserId,string? DisplayName,bool Eligible,PanelDelegationPermission[] Permissions);
public static class MoonDelegationEndpoints
{
    private static readonly string[] Operations=["organization.register","organization.account.verify","company.activate","finance.correction.approve","finance.settlement.verify","finance.own.read","finance.own.record"];
    public static void MapMoonDelegationEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1/panel-access/moon/delegation").RequireAuthorization();
        group.MapGet("/user/{userId:guid}",(Guid userId,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>ReadAsync(userId,caller,http,db,keycloak,ct));
        group.MapPost("/permission",(PanelDelegationChange input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>ChangeAsync(input,caller,http,db,keycloak,ct));
    }
    public static async Task<IResult> ReadAsync(Guid userId,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,IMoonInternalRoleVerifier verifier,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,PrincipalCapabilityBoundary.ManageSubordinateAccess,ct)).Allowed)return Results.Forbid();
        var target=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==userId,ct);
        if(target is null||target.ExternalSubject==caller.FindFirstValue("sub"))return Results.NotFound();
        var history=await db.DelegatedCapabilityEvents.AsNoTracking().Where(x=>x.ScopeKey=="moon"&&x.TargetUserId==userId).OrderBy(x=>x.Revision).ToListAsync(ct);
        var eligible=target.IsActive&&await verifier.IsActiveMoonAdminAsync(target.ExternalSubject,ct);
        if(!eligible&&history.Count==0)return Results.NotFound();
        if(history.Any(x=>x.TargetSubject!=target.ExternalSubject||!Operations.Contains(x.Operation,StringComparer.Ordinal)))
            return Results.Conflict(new{code="delegation_history_invalid"});
        try
        {
            var permissions=Operations.Select(op=>{
                var state=DelegatedCapabilityHistory.Replay("moon",null,userId,op,history.Where(x=>x.Operation==op));
                return new PanelDelegationPermission(userId,op,state.Revision,state.Granted);
            }).ToArray();
            return Results.Ok(new MoonDelegationView(userId,target.DisplayName,eligible,permissions));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="delegation_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="delegation_history_invalid"});}
    }
    public static async Task<IResult> ChangeAsync(PanelDelegationChange input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,IMoonInternalRoleVerifier verifier,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(!Operations.Contains(input.Operation,StringComparer.Ordinal))return Results.BadRequest(new{code="invalid_operation"});
        var result=await new ScopedCapabilityService(db,verifier).SetAsync(caller,new("moon",null,input.TargetUserId,input.Operation,input.Grant,input.ExpectedRevision,input.CommandId),ct);
        return result.Code switch
        {
            "applied"=>Results.Ok(new{result.Code,result.Revision}),
            "principal_required" or "authority_required" or "authority_interrupted" or "scope_unavailable"=>Results.Forbid(),
            "target_not_eligible" or "invalid_delegation_command"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
    }
}
