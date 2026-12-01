using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public interface IPrincipalSessionVerifier
{
    Task<string?> ReadCurrentMobileAsync(string subject,string sessionId,string role,CancellationToken ct);
}
public sealed record MyPrincipalAppointment(Guid OrganizationId,int Revision,string State,
    string? DisplayName=null,DateTimeOffset? ManagementStartedAtUtc=null);
public sealed record PrincipalAcceptanceInput(int ExpectedRevision,Guid CommandId);
public static class PrincipalAcceptanceEndpoints
{
    private sealed record Scope(string Key,Guid Org,Guid RoleId,string Role);
    public static void MapPrincipalAcceptanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1/panel-access/principal-acceptance/{panel}").RequireAuthorization();
        group.MapGet("",ReadAsync);
        group.MapPost("",(string panel,Guid? organizationId,PrincipalAcceptanceInput input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,KeycloakAccountClient keycloak,CancellationToken ct)=>AcceptAsync(panel,organizationId,input,caller,http,db,keycloak,ct));
    }
    private static string? Claim(ClaimsPrincipal caller,string name)
    {
        var values=caller.FindAll(name).Select(x=>x.Value).ToArray();
        return values.Length==1&&!string.IsNullOrWhiteSpace(values[0])?values[0]:null;
    }
    private static async Task<Scope?> Resolve(string panel,Guid? org,MoonDbContext db,CancellationToken ct)
    {
        if(panel=="aineh"&&org is null)
        {
            var rows=await db.Organizations.AsNoTracking().Where(x=>x.Type=="creative_house").Take(2).ToListAsync(ct);
            return rows.Count==1&&rows[0].Status=="active"?new("aineh",rows[0].Id,SystemRoles.ProductOwnerId,SystemRoles.ProductOwner):null;
        }
        if(panel=="organization"&&org is Guid id&&id!=Guid.Empty
            &&await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==id&&x.Status=="active"&&(x.Type=="emdad"||x.Type=="supervisor"),ct))
            return new(PrincipalDesignationHistory.OrganizationScope(id),id,SystemRoles.SupervisorId,SystemRoles.Supervisor);
        return null;
    }
    private static async Task<(AppUser User,Guid Member,string Role)?> OwnIdentity(Scope scope,ClaimsPrincipal caller,MoonDbContext db,CancellationToken ct)
    {
        var sub=Claim(caller,"sub");
        if(caller.Identity?.IsAuthenticated!=true||sub is null)return null;
        var user=await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.ExternalSubject==sub&&x.IsActive,ct);
        if(user is null)return null;
        var member=await PrincipalManagerMembership.ResolveAsync(db,scope.Key,scope.Org,user.Id,ct);
        return member is not null&&PrincipalManagerMembership.MatchesCaller(member,caller)
            ?(user,member.Id,member.Role):null;
    }
    private static async Task<RecordedPrincipalState> State(Scope scope,MoonDbContext db,CancellationToken ct)
    {
        var events=await db.PrincipalDesignationEvents.AsNoTracking().Where(x=>x.ScopeKey==scope.Key).OrderBy(x=>x.Revision).ToListAsync(ct);
        return PrincipalDesignationHistory.Replay(scope.Key,scope.Org,events);
    }
    public static async Task<IResult> ReadAsync(string panel,Guid? organizationId,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var scope=await Resolve(panel,organizationId,db,ct);
        if(scope is null||await OwnIdentity(scope,caller,db,ct) is not { } own)return Results.Forbid();
        try
        {
            var state=await State(scope,db,ct);
            if(state.RecordedUserId!=own.User.Id||state.RecordedSubject!=own.User.ExternalSubject)return Results.NotFound();
            // The accepted event, not account creation or appointment issuance,
            // is the authoritative recorded start of this management term.
            DateTimeOffset? started=null;
            if(state.State==PrincipalDesignationHistory.Accepted)
            {
                if(state.LastEventId is not Guid accepted)return Results.Conflict(new{code="principal_history_invalid"});
                started=await db.PrincipalDesignationEvents.AsNoTracking()
                    .Where(e=>e.Id==accepted&&e.Kind==PrincipalDesignationKinds.Accepted&&e.TargetUserId==own.User.Id)
                    .Select(e=>(DateTimeOffset?)e.OccurredAtUtc).SingleOrDefaultAsync(ct);
                if(started is null)return Results.Conflict(new{code="principal_history_invalid"});
            }
            return Results.Ok(new MyPrincipalAppointment(scope.Org,state.Revision,state.State,own.User.DisplayName,started));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="principal_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="principal_history_invalid"});}
    }
    public static async Task<IResult> AcceptAsync(string panel,Guid? organizationId,PrincipalAcceptanceInput input,ClaimsPrincipal caller,HttpContext http,MoonDbContext db,IPrincipalSessionVerifier sessions,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        var scope=await Resolve(panel,organizationId,db,ct);
        if(scope is null||await OwnIdentity(scope,caller,db,ct) is not { } own)return Results.Forbid();
        var cmd=new PrincipalDesignationCommand(scope.Key,scope.Org,PrincipalDesignationOperations.Accept,own.User.Id,input.ExpectedRevision,input.CommandId);
        var result=await new PrincipalDesignationCommands(db,new AcceptanceVerifier(db,scope,sessions)).ExecuteAsync(caller,cmd,ct);
        return result.Code switch
        {
            "applied"=>Results.Ok(new MyPrincipalAppointment(scope.Org,result.RecordedState!.Revision,result.RecordedState.State)),
            "authority_not_verified" or "mobile_acceptance_not_verified" or "target_not_eligible"=>Results.Forbid(),
            "invalid_command"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
    }
    private sealed class AcceptanceVerifier(MoonDbContext db,Scope scope,IPrincipalSessionVerifier sessions):IPrincipalCommandEvidenceVerifier
    {
        public async Task<VerifiedPrincipalCommandEvidence?> VerifyAsync(ClaimsPrincipal caller,PrincipalDesignationCommand cmd,CancellationToken ct)
        {
            if(db.Database.CurrentTransaction is null||cmd.Operation!=PrincipalDesignationOperations.Accept||cmd.ScopeKey!=scope.Key||cmd.OrganizationId!=scope.Org)return null;
            if(await OwnIdentity(scope,caller,db,ct) is not { } own||own.User.Id!=cmd.TargetUserId)return null;
            // Same row locks as the actual command, before checking the admission evidence.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={scope.Org} FOR UPDATE",ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.users WHERE \"Id\"={own.User.Id} FOR UPDATE",ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.memberships WHERE \"UserId\"={own.User.Id} FOR UPDATE",ct);
            if(await OwnIdentity(scope,caller,db,ct) is not { } current||current.User.Id!=own.User.Id||current.Member!=own.Member||current.Role!=own.Role)return null;
            RecordedPrincipalState state;
            try{state=await State(scope,db,ct);}
            catch(InvalidOperationException){return null;}
            catch(OverflowException){return null;}
            if(state.State!=PrincipalDesignationHistory.Pending||state.RecordedUserId!=own.User.Id||state.RecordedSubject!=own.User.ExternalSubject
                ||state.Revision!=cmd.ExpectedRevision||state.LastEventId is not Guid appointment)return null;
            var evt=await db.PrincipalDesignationEvents.AsNoTracking().SingleAsync(x=>x.Id==appointment,ct);
            var userId=own.User.Id.ToString();var memberId=own.Member.ToString();var orgId=scope.Org.ToString();
            if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.OccurredAtUtc>=evt.OccurredAtUtc&&
                ((a.SubjectType=="user"&&a.SubjectId==userId&&a.Action=="identity.user.deactivated")||
                 (a.SubjectType=="membership"&&a.SubjectId==memberId&&a.Action=="identity.membership.deactivated")||
                 (a.SubjectType=="organization"&&a.SubjectId==orgId&&a.Action=="identity.organization.deactivated")),ct))return null;
            if(Claim(caller,"sid") is not string sid||!KeycloakAccountClient.IsOpaqueSessionId(sid))return null;
            var mobile=await sessions.ReadCurrentMobileAsync(own.User.ExternalSubject,sid,own.Role,ct);
            if(mobile is null)return null;
            var evidence=PrincipalMobileEvidence.Verify(caller,own.User.ExternalSubject,mobile,evt.OccurredAtUtc,DateTimeOffset.UtcNow);
            if(evidence is null)return null;
            // A consumed challenge can accept only one appointment, across all scopes.
            // The global Moon lock is held by the command during this check and insert.
            if(await db.PrincipalDesignationEvents.AsNoTracking().AnyAsync(x=>x.Kind==PrincipalDesignationKinds.Accepted&&x.EvidenceRef==evidence,ct))return null;
            return new(own.User.ExternalSubject,evidence,false,false,true);
        }
    }
}
