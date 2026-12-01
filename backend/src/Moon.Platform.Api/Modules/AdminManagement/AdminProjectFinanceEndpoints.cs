using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.AdminManagement;

// The view describes only the recorded direct receipt and execution payout
// categories. It is neither available cash, nor revenue of Moon, nor settlement.
public sealed record AdminProjectFinanceView(Guid ProjectId,Guid? OrganizationId,string? OrganizationName,
    string Status,string? OriginalReceiptsRial=null,string? OriginalPayoutsRial=null,
    string? CorrectedReceiptsRial=null,string? CorrectedPayoutsRial=null,int? ApprovedCorrectionCount=null);

public static class AdminProjectFinanceEndpoints
{
    public static void MapAdminProjectFinanceEndpoints(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/finance",ReadAsync).RequireAuthorization();

    public static async Task<IResult> ReadAsync(Guid projectId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=new ScopedCapabilityService(db);
        if(!(await auth.AuthorizeAsync(caller,"moon",null,"finance.correction.approve",ct)).Allowed
            &&!(await auth.AuthorizeAsync(caller,"moon",null,"finance.settlement.verify",ct)).Allowed)
            return Results.Forbid();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE",ct);
        if(!await db.Projects.AsNoTracking().AnyAsync(x=>x.Id==projectId,ct))return Results.NotFound();
        var receiving=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(receiving is null)return Results.Ok(new AdminProjectFinanceView(projectId,null,null,"not_assigned"));
        var organization=await db.Organizations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==receiving.RegisteredOrganizationId,ct);
        if(organization is null||organization.Type is not ("supervisor" or "emdad"))
            return Results.Ok(new AdminProjectFinanceView(projectId,null,null,"requires_review"));
        var projection=await DirectFinancialCorrectionProjection.ReadLockedAsync(db,projectId,organization.Id,ct);
        if(projection.Code!="projected"||projection.Amounts is not { } amount)
            return Results.Ok(new AdminProjectFinanceView(projectId,organization.Id,organization.Name,
                projection.Code=="correction_approval_pending"?"correction_pending":"requires_review"));
        // Zero in a sum of no recorded rows is not an attestation of no bank
        // activity. Distinguish an empty register from a populated projection.
        var key=projectId.ToString("D");
        var hasRows=await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==key
                &&x.Action==Moon.Platform.Api.Modules.Execution.DirectExecutionPayments.PaymentAction,ct);
        if(!hasRows)return Results.Ok(new AdminProjectFinanceView(projectId,organization.Id,organization.Name,"no_records"));
        return Results.Ok(new AdminProjectFinanceView(projectId,organization.Id,organization.Name,"recorded",
            Format(amount.OriginalReceiptsRial),Format(amount.OriginalPayoutsRial),Format(amount.CorrectedReceiptsRial),
            Format(amount.CorrectedPayoutsRial),amount.Corrections.Count));
    }
    private static string Format(decimal amount)=>amount.ToString("0",CultureInfo.InvariantCulture);
}
