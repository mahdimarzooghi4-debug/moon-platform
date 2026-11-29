using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Identity;

public sealed record MyMoonPrincipalAppointment(Guid? OrganizationId,int Revision,string State);

public static class MoonPrincipalAcceptanceEndpoints
{
    public static void MapMoonPrincipalAcceptanceEndpoints(this IEndpointRouteBuilder app)
    {
        // Literal moon route takes precedence over the existing {panel} route.
        // No owner appointment, replacement, removal or operator transport here.
        var group=app.MapGroup("/api/v1/panel-access/principal-acceptance/moon").RequireAuthorization();
        group.MapGet("",ReadAsync);
        group.MapPost("",(Guid? organizationId,PrincipalAcceptanceInput input,ClaimsPrincipal caller,
            HttpContext http,MoonDbContext db,IConfiguration configuration,KeycloakAccountClient keycloak,CancellationToken ct)=>
            AcceptAsync(organizationId,input,caller,http,db,configuration,keycloak,ct));
    }
    private static MoonOwnerAppointmentBinding? Binding(IConfiguration configuration)
    {
        // Disabled by default; no fallback key. A separate owner-controlled
        // secret provisioning and activation process must supply the same key.
        if(!string.Equals(configuration["MoonOwnerPrincipal:AcceptanceEnabled"],"true",StringComparison.OrdinalIgnoreCase)
            ||configuration["MoonOwnerPrincipal:BindingKeyBase64"] is not {Length:>=44 and <=88} encoded)return null;
        byte[] key;
        try{key=Convert.FromBase64String(encoded);}
        catch(FormatException){return null;}
        try
        {
            return key.Length>=32&&key.Length<=64&&Convert.ToBase64String(key)==encoded
                ?new MoonOwnerAppointmentBinding(key):null;
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    private static async Task<AppUser?> OwnUser(ClaimsPrincipal caller,MoonDbContext db,CancellationToken ct)
    {
        if(caller.Identity?.IsAuthenticated!=true||!caller.HasClaim("roles",SystemRoles.SystemAdmin))return null;
        var subjects=caller.FindAll("sub").Select(x=>x.Value).ToArray();
        if(subjects.Length!=1||string.IsNullOrWhiteSpace(subjects[0])||subjects[0].Length>200)return null;
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(x=>x.ExternalSubject==subjects[0]&&x.IsActive,ct);
    }
    public static async Task<IResult> ReadAsync(Guid? organizationId,ClaimsPrincipal caller,HttpContext http,
        MoonDbContext db,IConfiguration configuration,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(organizationId is not null)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        if(await OwnUser(caller,db,ct) is not { } own)return Results.Forbid();
        if(Binding(configuration) is null)return Results.StatusCode(503);
        try
        {
            var rows=await db.PrincipalDesignationEvents.AsNoTracking().Where(x=>x.ScopeKey=="moon").OrderBy(x=>x.Revision).ToListAsync(ct);
            var state=PrincipalDesignationHistory.Replay("moon",null,rows);
            if(state.RecordedUserId!=own.Id||state.RecordedSubject!=own.ExternalSubject)return Results.NotFound();
            return Results.Ok(new MyMoonPrincipalAppointment(null,state.Revision,state.State));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="principal_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="principal_history_invalid"});}
    }
    public static async Task<IResult> AcceptAsync(Guid? organizationId,PrincipalAcceptanceInput input,ClaimsPrincipal caller,
        HttpContext http,MoonDbContext db,IConfiguration configuration,IPrincipalSessionVerifier sessions,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(organizationId is not null)return Results.BadRequest();
        if(await OwnUser(caller,db,ct) is not { } own)return Results.Forbid();
        if(Binding(configuration) is not { } binding)return Results.StatusCode(503);
        var result=await MoonOwnerPrincipalCommands.AcceptPendingAsync(db,binding,sessions,caller,own.Id,input.ExpectedRevision,input.CommandId,ct);
        return result.Code switch
        {
            "applied"=>Results.Ok(new MyMoonPrincipalAppointment(null,result.RecordedState!.Revision,result.RecordedState.State)),
            "authority_not_verified" or "mobile_acceptance_not_verified" or "target_not_eligible" or "pending_target_required"=>Results.Forbid(),
            "invalid_command"=>Results.BadRequest(new{result.Code}),
            _=>Results.Conflict(new{result.Code})
        };
    }
}
