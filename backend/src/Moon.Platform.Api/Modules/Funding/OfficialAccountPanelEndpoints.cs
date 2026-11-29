using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OfficialAccountPanelView(Guid OrganizationId,int Revision,string Status);

public static class OfficialAccountPanelEndpoints
{
    public static void MapOfficialAccountPanelEndpoints(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/official-account",ReadAsync).RequireAuthorization();

    public static async Task<IResult> ReadAsync(Guid organizationId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId),organizationId,"organization.account.register",ct);
        if(!auth.Allowed)return Results.Forbid();
        var rows=await db.OfficialAccountEvents.AsNoTracking().Where(x=>x.OrganizationId==organizationId)
            .OrderBy(x=>x.Revision).ToListAsync(ct);
        try
        {
            var current=OfficialAccountHistory.Replay(organizationId,rows);
            return Results.Ok(new OfficialAccountPanelView(organizationId,current.Revision,
                current.HasRecordedVerification?"verification_recorded":current.RegistrationEventId.HasValue?"registration_recorded":"not_recorded"));
        }
        catch(InvalidOperationException){return Results.Conflict(new{code="official_account_history_invalid"});}
        catch(OverflowException){return Results.Conflict(new{code="official_account_history_invalid"});}
    }
}
