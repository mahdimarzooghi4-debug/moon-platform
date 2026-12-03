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
    IReadOnlyList<PrincipalCandidate> Candidates,bool HasNextPage,Guid? PendingOnlineSessionCleanup,string? RecordedUserName = null);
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
        group.MapPost("/{organizationId:guid}/revoke",(Guid organizationId,PrincipalAppointmentInput input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>ChangeAsync(organizationId,PrincipalDesignationOperations.Revoke,input,caller,http,db,keycloak,keycloak,ct));
        group.MapPost("/{organizationId:guid}/replace",(Guid organizationId,PrincipalAppointmentInput input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>ChangeAsync(organizationId,PrincipalDesignationOperations.Replace,input,caller,http,db,keycloak,keycloak,ct));
        group.MapPost("/{organizationId:guid}/session-cleanup/{revocationId:guid}",(Guid organizationId,Guid revocationId,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>RetryCleanupAsync(organizationId,revocationId,caller,http,db,keycloak,ct));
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
            where m.OrganizationId==scope.Id&&m.IsActive&&u.IsActive&&
                ((r.Id==scope.RoleId&&r.Code==scope.Role) ||
                 (scope.Panel=="aineh"&&r.Id==SystemRoles.CreativeHouseManagerId&&r.Code==AccountRoleContract.CreativeHouseManager) ||
                 (scope.Panel=="organization"&&r.Id==SystemRoles.OrganizationManagerId&&r.Code==AccountRoleContract.OrganizationManager))
            select new { UserId=u.Id, u.DisplayName }).Distinct()
            .OrderBy(x=>x.DisplayName).ThenBy(x=>x.UserId)
            .Skip(((page??1)-1)*PageSize).Take(PageSize+1).ToListAsync(ct);
        // Display the oldest outstanding cleanup in this exact scope. Never
        // describe a database revocation as confirmed remote session removal.
        Guid? pending=null;
        foreach(var revoked in history.Where(x=>x.Kind==PrincipalDesignationKinds.Revoked))
        {
            var refId=revoked.Id.ToString("D");
            if(!await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.Action=="identity.principal.online_sessions_verified"&&x.SubjectType=="principal_revocation"&&x.SubjectId==refId,ct))
            {pending=revoked.Id;break;}
        }
        var recordedUserName = state.RecordedUserId is Guid recordedUserId
            ? await db.Users.AsNoTracking().Where(user => user.Id == recordedUserId)
                .Select(user => user.DisplayName).SingleOrDefaultAsync(ct)
            : null;
        return Results.Ok(new PrincipalPositionView(scope.Id,scope.Panel,state.Revision,state.State,state.RecordedUserId,rows.Take(PageSize).Select(x=>new PrincipalCandidate(x.UserId,x.DisplayName)).ToArray(),rows.Count>PageSize,pending,recordedUserName));
    }
    // Explicit initial appointment; no activation without acceptance.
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
    public static async Task<IResult> ChangeAsync(Guid organizationId,string operation,PrincipalAppointmentInput input,ClaimsPrincipal caller,
        HttpContext http,MoonDbContext db,IPrincipalAppointmentEligibility eligibility,IPrincipalOnlineSessionTerminator terminator,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(operation is not (PrincipalDesignationOperations.Revoke or PrincipalDesignationOperations.Replace))return Results.BadRequest();
        Scope? scope;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!await Manage(caller,db,ct))return Results.Forbid();
            scope=await Resolve(organizationId,db,ct);
            if(scope is null)return Results.NotFound();
        }
        var command=new PrincipalDesignationCommand(scope.Key,scope.Id,operation,input.TargetUserId,input.ExpectedRevision,input.CommandId);
        var result=await new PrincipalDesignationCommands(db,new AppointmentVerifier(db,eligibility,scope)).ExecuteAsync(caller,command,ct);
        if(!result.Succeeded)return result.Code switch
        {
            "authority_not_verified" or "moon_principal_required"=>Results.Forbid(),
            "invalid_command" or "target_not_eligible" or "target_not_found"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
        var correlation=input.CommandId.ToString("D");
        var revoked=await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync(x=>x.ScopeKey==scope.Key&&x.CorrelationId==correlation&&x.Kind==PrincipalDesignationKinds.Revoked,ct);
        // The local authority transition is already committed. Remote failure
        // cannot undo it; return a distinct, recoverable cleanup status.
        var cleanup=await new PrincipalOnlineSessionTermination(db,terminator).ReconcileAsync(revoked.Id,ct);
        return Results.Ok(new{result.Code,result.RecordedState!.State,result.RecordedState.Revision,result.RecordedState.RecordedUserId,RevocationId=revoked.Id,OnlineSessionCleanup=cleanup});
    }
    public static async Task<IResult> RetryCleanupAsync(Guid organizationId,Guid revocationId,ClaimsPrincipal caller,HttpContext http,
        MoonDbContext db,IPrincipalOnlineSessionTerminator terminator,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!await Manage(caller,db,ct))return Results.Forbid();
            var scope=await Resolve(organizationId,db,ct);
            if(scope is null||!await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(x=>x.Id==revocationId&&x.ScopeKey==scope.Key&&x.OrganizationId==scope.Id&&x.Kind==PrincipalDesignationKinds.Revoked,ct))
                return Results.NotFound();
        }
        var status=await new PrincipalOnlineSessionTermination(db,terminator).ReconcileAsync(revocationId,ct);
        return Results.Ok(new{OnlineSessionCleanup=status});
    }
    private sealed class AppointmentVerifier(MoonDbContext db,IPrincipalAppointmentEligibility eligibility,Scope scope):IPrincipalCommandEvidenceVerifier
    {
        public async Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand cmd,CancellationToken ct)
        {
            var subjects=caller.FindAll("sub").Select(x=>x.Value).ToArray();
            if(cmd.Operation is not (PrincipalDesignationOperations.Appoint or PrincipalDesignationOperations.Replace or PrincipalDesignationOperations.Revoke)
                ||cmd.ScopeKey!=scope.Key||cmd.OrganizationId!=scope.Id
                ||caller.Identity?.IsAuthenticated!=true||!caller.HasClaim("roles",SystemRoles.SystemAdmin)
                ||subjects.Length!=1||string.IsNullOrWhiteSpace(subjects[0]))return null;
            if(cmd.Operation!=PrincipalDesignationOperations.Revoke)
            {
                var target=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==cmd.TargetUserId&&x.IsActive,ct);
                if(target is null)return null;
                // Pin the exact candidate membership before asking the live realm.
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={scope.Id} FOR UPDATE",ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.users WHERE \"Id\"={target.Id} FOR UPDATE",ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.memberships WHERE \"UserId\"={target.Id} FOR UPDATE",ct);
                var member=await PrincipalManagerMembership.ResolveAsync(db,scope.Key,scope.Id,target.Id,ct);
                if(member is null||!await eligibility.CanAppointAsync(target.ExternalSubject,member.Role,ct))return null;
            }
            // Evidence is the exact server-authorized appointment command, not a
            // claimed OTP success. Acceptance remains a distinct future operation.
            return new(subjects[0],"moon-appointment:"+cmd.CommandId.ToString("D"),false,true,false);
        }
    }
}
