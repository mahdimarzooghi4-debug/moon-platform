using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public interface IPrincipalAppointmentEligibility
{
    Task<bool> CanAppointAsync(string subject,string role,CancellationToken ct);
}
public sealed record PrincipalContextItem(Guid OrganizationId,string Name,string Panel);
public sealed record PrincipalContextPage(IReadOnlyList<PrincipalContextItem> Items,bool HasNextPage);
public sealed record PrincipalCandidate(Guid UserId,string? DisplayName);
public sealed record PrincipalPositionView(Guid OrganizationId,string Panel,int Revision,string State,Guid? RecordedUserId,
    IReadOnlyList<PrincipalCandidate> Candidates,bool HasNextPage);
public sealed record PrincipalAppointmentInput(Guid TargetUserId,int ExpectedRevision,Guid CommandId);

public static class PrincipalAppointmentEndpoints
{
    private const int PageSize=30;
    private sealed record Scope(Guid Id,string Key,string Panel,Guid RoleId,string Role);
    public static void MapPrincipalAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1/panel-access/moon/principal-appointments").RequireAuthorization();
        group.MapGet("/contexts",ListAsync);
        group.MapGet("/{organizationId:guid}",ReadAsync);
        group.MapPost("/{organizationId:guid}",(Guid organizationId,PrincipalAppointmentInput input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>AppointAsync(organizationId,input,caller,http,db,keycloak,ct));
    }
    private static async Task<bool> Manage(ClaimsPrincipal caller,MoonDbContext db,CancellationToken ct)=>
        (await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,PrincipalCapabilityBoundary.ManageSubordinateAccess,ct)).Allowed;
    private static async Task<Scope?> Resolve(Guid id,MoonDbContext db,CancellationToken ct)
    {
        var o=await db.Organizations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.Status=="active",ct);
        if(o is null)return null;
        if(o.Type=="creative_house"&&await db.Organizations.CountAsync(x=>x.Type=="creative_house",ct)==1)
            return new(id,"aineh","aineh",SystemRoles.ProductOwnerId,SystemRoles.ProductOwner);
        if(o.Type is "emdad" or "supervisor")
            return new(id,PrincipalDesignationHistory.OrganizationScope(id),"organization",SystemRoles.SupervisorId,SystemRoles.Supervisor);
        return null;
    }
    public static async Task<IResult> ListAsync(int? page,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(page is <1 or >100000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await Manage(caller,db,ct))return Results.Forbid();
        var single=await db.Organizations.CountAsync(x=>x.Type=="creative_house",ct)==1;
        var rows=await db.Organizations.AsNoTracking().Where(x=>x.Status=="active"&&(x.Type=="emdad"||x.Type=="supervisor"||(single&&x.Type=="creative_house")))
            .OrderBy(x=>x.Name).ThenBy(x=>x.Id).Skip(((page??1)-1)*PageSize).Take(PageSize+1)
            .Select(x=>new PrincipalContextItem(x.Id,x.Name,x.Type=="creative_house"?"aineh":"organization")).ToListAsync(ct);
        return Results.Ok(new PrincipalContextPage(rows.Take(PageSize).ToArray(),rows.Count>PageSize));
    }
    public static async Task<IResult> ReadAsync(Guid organizationId,int? page,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(page is <1 or >100000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await Manage(caller,db,ct))return Results.Forbid();
        var scope=await Resolve(organizationId,db,ct);
        if(scope is null)return Results.NotFound();
        var history=await db.PrincipalDesignationEvents.AsNoTracking().Where(x=>x.ScopeKey==scope.Key).OrderBy(x=>x.Revision).ToListAsync(ct);
        RecordedPrincipalState state;
        try{state=PrincipalDesignationHistory.Replay(scope.Key,scope.Id,history);}
        catch(InvalidOperationException){return Results.Conflict(new{code="principal_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="principal_history_invalid"});}
        var rows=await (from m in db.Memberships.AsNoTracking()
            join u in db.Users.AsNoTracking() on m.UserId equals u.Id
            join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
            where m.OrganizationId==scope.Id&&m.IsActive&&u.IsActive&&r.Id==scope.RoleId&&r.Code==scope.Role
            orderby u.DisplayName,u.Id
            select new PrincipalCandidate(u.Id,u.DisplayName))
            .Skip(((page??1)-1)*PageSize).Take(PageSize+1).ToListAsync(ct);
        return Results.Ok(new PrincipalPositionView(scope.Id,scope.Panel,state.Revision,state.State,state.RecordedUserId,rows.Take(PageSize).ToArray(),rows.Count>PageSize));
    }
    // Deliberately limited to a vacant position. Replacement/revocation and
    // acceptance need the separate real session/mobile evidence path.
    public static async Task<IResult> AppointAsync(Guid organizationId,PrincipalAppointmentInput input,ClaimsPrincipal caller,HttpContext http,
        MoonDbContext db,IPrincipalAppointmentEligibility eligibility,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        Scope? scope;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!await Manage(caller,db,ct))return Results.Forbid();
            scope=await Resolve(organizationId,db,ct);
            if(scope is null)return Results.NotFound();
        }
        var cmd=new PrincipalDesignationCommand(scope.Key,scope.Id,PrincipalDesignationOperations.Appoint,input.TargetUserId,input.ExpectedRevision,input.CommandId);
        var result=await new PrincipalDesignationCommands(db,new AppointmentVerifier(db,eligibility,scope)).ExecuteAsync(caller,cmd,ct);
        return result.Code switch
        {
            "applied"=>Results.Ok(new{result.Code,result.RecordedState!.State,result.RecordedState.Revision,result.RecordedState.RecordedUserId}),
            "authority_not_verified" or "moon_principal_required"=>Results.Forbid(),
            "invalid_command" or "target_not_eligible" or "target_not_found"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
    }
    private sealed class AppointmentVerifier(MoonDbContext db,IPrincipalAppointmentEligibility eligibility,Scope scope):IPrincipalCommandEvidenceVerifier
    {
        public async Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand cmd,CancellationToken ct)
        {
            var subjects=caller.FindAll("sub").Select(x=>x.Value).ToArray();
            if(cmd.Operation!=PrincipalDesignationOperations.Appoint||cmd.ScopeKey!=scope.Key||cmd.OrganizationId!=scope.Id
                ||caller.Identity?.IsAuthenticated!=true||!caller.HasClaim("roles",SystemRoles.SystemAdmin)
                ||subjects.Length!=1||string.IsNullOrWhiteSpace(subjects[0]))return null;
            var target=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.TargetUserId&&x.IsActive,ct);
            if(target is null||!await eligibility.CanAppointAsync(target.ExternalSubject,scope.Role,ct))return null;
            // Evidence is the exact server-authorized appointment command, not a
            // claimed OTP success. Acceptance remains a distinct future operation.
            return new(subjects[0],"moon-appointment:"+cmd.CommandId.ToString("D"),false,true,false);
        }
    }
}
