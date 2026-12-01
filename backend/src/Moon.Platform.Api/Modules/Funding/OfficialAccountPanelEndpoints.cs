using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OfficialAccountPanelView(Guid OrganizationId,int Revision,string Status,
    Guid? AccountRef=null,bool EvidenceSourceAvailable=false);
public sealed record RegisterOfficialAccount(Guid AccountRef,int ExpectedRevision,Guid CommandId);
public sealed record VerifyOfficialAccount(Guid AccountRef,int ExpectedRevision,Guid CommandId);

public static class OfficialAccountPanelEndpoints
{
    public static void MapOfficialAccountPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/official-account",ReadAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/official-account",RegisterAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/admin-panel/organizations/{organizationId:guid}/official-account",ReadMoonAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/admin-panel/organizations/{organizationId:guid}/official-account/verify",VerifyAsync).RequireAuthorization();
    }

    // Exactly one trusted source. A client-supplied account reference is only
    // a locator, never proof of ownership or live bank readiness.
    private static IOfficialAccountAdmission? Admission(HttpContext context)
    {
        var sources=context.RequestServices?.GetServices<IOfficialAccountAdmission>().Take(2).ToArray();
        return sources is {Length:1}?sources[0]:null;
    }

    private static Task<ScopedCapabilityResult> AuthorizeAsync(MoonDbContext db,ClaimsPrincipal caller,Guid org,bool moon,CancellationToken ct)
        =>moon?new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,"organization.account.verify",ct)
            :new ScopedCapabilityService(db).AuthorizeAsync(caller,PrincipalDesignationHistory.OrganizationScope(org),
                org,"organization.account.register",ct);

    private static Task<bool> IsReceivingOrganization(MoonDbContext db,Guid org,CancellationToken ct)
        =>db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==org&&x.Status=="active"
            &&(x.Type=="emdad"||x.Type=="supervisor"),ct);

    public static Task<IResult> ReadAsync(Guid organizationId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)=>ReadCoreAsync(organizationId,caller,context,db,false,ct);

    public static Task<IResult> ReadMoonAsync(Guid organizationId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)=>ReadCoreAsync(organizationId,caller,context,db,true,ct);

    private static async Task<IResult> ReadCoreAsync(Guid organizationId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,bool moon,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!(await AuthorizeAsync(db,caller,organizationId,moon,ct)).Allowed)return Results.Forbid();
        if(!await IsReceivingOrganization(db,organizationId,ct))return Results.NotFound();
        var rows=await db.OfficialAccountEvents.AsNoTracking().Where(x=>x.OrganizationId==organizationId)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        try
        {
            var current=OfficialAccountHistory.Replay(organizationId,rows);
            return Results.Ok(View(current,Admission(context)is not null));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="official_account_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="official_account_history_invalid"});}
    }

    public static Task<IResult> RegisterAsync(Guid organizationId,RegisterOfficialAccount input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)=>ExecuteAsync(
            new(organizationId,input.AccountRef,OfficialAccountHistory.Registered,input.ExpectedRevision,input.CommandId),
            caller,context,db,false,ct);

    public static Task<IResult> VerifyAsync(Guid organizationId,VerifyOfficialAccount input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)=>ExecuteAsync(
            new(organizationId,input.AccountRef,OfficialAccountHistory.Verified,input.ExpectedRevision,input.CommandId),
            caller,context,db,true,ct);

    private static async Task<IResult> ExecuteAsync(OfficialAccountCommand command,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,bool moon,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!(await AuthorizeAsync(db,caller,command.OrganizationId,moon,ct)).Allowed)return Results.Forbid();
            if(!await IsReceivingOrganization(db,command.OrganizationId,ct))return Results.NotFound();
        }
        if(command.AccountRef==Guid.Empty||command.CommandId==Guid.Empty||command.ExpectedRevision<0)
            return Results.BadRequest(new{code="invalid_account_command"});
        var admission=Admission(context);
        if(admission is null)return Results.Json(new{code="official_account_evidence_source_unavailable"},statusCode:503);
        // The command independently reauthorizes under the transaction locks.
        var result=await new OfficialAccountCommands(db,admission).ExecuteAsync(caller,command,ct);
        if(result.Code=="applied"&&result.Account is not null)return Results.Ok(View(result.Account,true));
        if(result.Code=="account_authority_required")return Results.Forbid();
        if(result.Code=="registered_organization_required")return Results.NotFound();
        return Results.Conflict(new{code=result.Code});
    }

    private static OfficialAccountPanelView View(RecordedOfficialAccount account,bool sourceAvailable)=>
        new(account.OrganizationId,account.Revision,account.HasRecordedVerification?"verification_recorded":
            account.RegistrationEventId.HasValue?"registration_recorded":"not_recorded",account.AccountRef,sourceAvailable);
}
