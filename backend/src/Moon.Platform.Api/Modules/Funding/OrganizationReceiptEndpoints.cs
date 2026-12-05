using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OrganizationReceiptItem(Guid ReceiptId, Guid ProjectId, string ProjectTitle, string AmountRial,
    DateTimeOffset ReceivedAtUtc, string CorrectionStatus, bool CanRequestCorrection = false, string? ContributorKind = null);

public sealed record OrganizationReceiptPage(IReadOnlyList<OrganizationReceiptItem> Items, bool HasNextPage);

public sealed record RegisterOrganizationReceipt(Guid ProjectId,Guid ExpectedVersionId,Guid ExpectedAssociationId,
    Guid EvidenceId,Guid CommandId);
public sealed record ResolveOrganizationReservation(Guid? ReceiptId,Guid CommandId);
public sealed record OrganizationPendingReservation(Guid ReservationId,Guid ProjectId,Guid ExpectedVersionId,
    Guid ExpectedAssociationId,string ProjectTitle,string AmountRial,DateTimeOffset ReservedAtUtc);
public sealed record OrganizationPendingReservationPage(IReadOnlyList<OrganizationPendingReservation> Items,bool HasNextPage);

public static class OrganizationReceiptEndpoints
{
    private const int PageSize = 30;

    public static void MapOrganizationReceiptEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/receipts",ListAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/receipts",RecordAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/pending-reservations",PendingAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/pending-reservations/{reservationId:guid}/resolve",
            ResolveAsync).RequireAuthorization();
    }

    private static async Task<bool> AuthorizedAsync(MoonDbContext db,ClaimsPrincipal caller,Guid organizationId,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        return (await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId),organizationId,"finance.receipt.verify",ct)).Allowed;
    }

    // No client amount, contributor identity, phone, bank status or verification flag.
    // The domain repeats authorization and rechecks bank evidence under its locks.
    public static async Task<IResult> RecordAsync(Guid organizationId,RegisterOrganizationReceipt input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!await AuthorizedAsync(db,caller,organizationId,ct))return Results.Forbid();
        if(input.ProjectId==Guid.Empty||input.ExpectedVersionId==Guid.Empty||input.ExpectedAssociationId==Guid.Empty
            ||input.EvidenceId==Guid.Empty||input.CommandId==Guid.Empty)return Results.BadRequest(new{code="invalid_receipt_command"});
        var admission = ReceiptAdmission(context.RequestServices);
        if (admission is null)
            return Results.Json(new { code = "receipt_evidence_source_unavailable" }, statusCode: 503);
        var result=await new DirectFundingReceiptCommands(db,admission).RecordAsync(caller,
            new(input.ProjectId,organizationId,input.ExpectedVersionId,input.ExpectedAssociationId,input.EvidenceId,input.CommandId),ct);
        if(result.Code=="recorded")return Results.Ok(result);
        if(result.Code=="receipt_authority_required")return Results.Forbid();
        return Results.Conflict(new{code=result.Code});
    }

    private static IDirectReceiptAdmission? ReceiptAdmission(IServiceProvider? services)
    {
        if (services is null) return null;
        var adapters = services.GetServices<IDirectReceiptAdmission>().Take(2).ToArray();
        var gatewaySources = services.GetServices<IDirectGatewayReceiptSource>().Take(2).ToArray();
        if (adapters.Length + gatewaySources.Length != 1) return null;
        return adapters.Length == 1 ? adapters[0] : new DirectGatewayReceiptAdmission(gatewaySources[0]);
    }

    public static async Task<IResult> ResolveAsync(Guid organizationId,Guid reservationId,ResolveOrganizationReservation input,
        ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!await AuthorizedAsync(db,caller,organizationId,ct))return Results.Forbid();
        if(reservationId==Guid.Empty||input.CommandId==Guid.Empty||input.ReceiptId==Guid.Empty)
            return Results.BadRequest(new{code="invalid_resolution"});
        var adapters=context.RequestServices?.GetServices<IContributionReservationAdmission>().Take(2).ToArray();
        if(adapters is not {Length:1})return Results.Json(new{code="reservation_evidence_source_unavailable"},statusCode:503);
        var result=await new DirectContributionReservationCommands(db,adapters[0]).ResolveAsync(caller,
            new(input.CommandId,reservationId,organizationId,input.ReceiptId),ct);
        if(result.Code=="resolved")return Results.Ok(result);
        if(result.Code=="receipt_authority_required")return Results.Forbid();
        if(result.Code=="reservation_not_found")return Results.NotFound();
        return Results.Conflict(new{code=result.Code});
    }

    public static async Task<IResult> PendingAsync(Guid organizationId,int? page,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        var number=page??1;
        if(number<1||number>int.MaxValue/PageSize)return Results.BadRequest(new{code="invalid_receipt_page"});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId),organizationId,"finance.receipt.verify",ct)).Allowed)
            return Results.Forbid();
        var rows=await (from r in db.DirectContributionReservations.AsNoTracking()
            join a in db.ProjectReceivingOrganizations.AsNoTracking() on r.ProjectId equals a.ProjectId
            join v in db.ProjectVersions.AsNoTracking() on r.ProjectVersionId equals v.Id
            where r.OrganizationId==organizationId&&a.RegisteredOrganizationId==organizationId&&a.AssociationId==r.AssociationId
                &&v.ProjectId==r.ProjectId&&!db.DirectReservationResolutions.Any(x=>x.ReservationId==r.Id)
            orderby r.ReservedAtUtc descending,r.Id descending
            select new {r.Id,r.ProjectId,r.ProjectVersionId,r.AssociationId,v.Title,r.AmountRial,r.ReservedAtUtc})
            .Skip((number-1)*PageSize).Take(PageSize+1).ToListAsync(ct);
        return Results.Ok(new OrganizationPendingReservationPage(rows.Take(PageSize).Select(r=>
            new OrganizationPendingReservation(r.Id,r.ProjectId,r.ProjectVersionId,r.AssociationId,r.Title,
                r.AmountRial.ToString(CultureInfo.InvariantCulture),r.ReservedAtUtc)).ToArray(),rows.Count>PageSize));
    }

    public static async Task<IResult> ListAsync(Guid organizationId, int? page, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var pageNumber = page ?? 1;
        if (pageNumber < 1 || pageNumber > int.MaxValue / PageSize)
            return Results.BadRequest(new { code = "invalid_receipt_page" });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var authority = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.receipt.verify", ct);
        if (!authority.Allowed)
            return Results.Forbid();

        var canRequest = FinancialCorrectionPanelEndpoints.Admission(context) is not null && (await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.correction.request", ct)).Allowed;
        var matches = await (
            from receipt in db.DirectFundingReceipts.AsNoTracking()
            join association in db.ProjectReceivingOrganizations.AsNoTracking() on receipt.ProjectId equals association.ProjectId
            join version in db.ProjectVersions.AsNoTracking() on receipt.ProjectVersionId equals version.Id
            where receipt.OrganizationId == organizationId && association.RegisteredOrganizationId == organizationId
                && association.AssociationId == receipt.AssociationId && version.ProjectId == receipt.ProjectId
            orderby receipt.ReceivedAtUtc descending, receipt.Id descending
            select new { receipt.Id, receipt.ProjectId, version.Title, receipt.AmountRial, receipt.ReceivedAtUtc, receipt.ContributorKind })
            .Skip((pageNumber - 1) * PageSize).Take(PageSize + 1).ToListAsync(ct);

        var pageItems = matches.Take(PageSize).ToArray();
        var keys = pageItems.Select(x => DirectFinancialCorrection.Receipt + ":" + x.Id.ToString("D")).ToArray();
        var correctionRows = keys.Length == 0
            ? new Dictionary<string, string[]>()
            : (await db.AuditEvents.AsNoTracking().Where(x => x.OrganizationId == organizationId.ToString("D")
                    && x.SubjectType == "direct_financial_correction" && keys.Contains(x.SubjectId)
                    && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction))
                .Select(x => new { x.SubjectId, x.Action }).ToListAsync(ct))
                .GroupBy(x => x.SubjectId, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.Select(row => row.Action).ToArray(), StringComparer.Ordinal);

        var items = pageItems.Select(x =>
        {
            var subject = DirectFinancialCorrection.Receipt + ":" + x.Id.ToString("D");
            var status = correctionRows.TryGetValue(subject, out var events)
                ? events.Contains(DirectFinancialCorrection.ApprovalAction) ? "approved" : "pending"
                : "none";
            return new OrganizationReceiptItem(x.Id, x.ProjectId, x.Title,
                x.AmountRial.ToString(CultureInfo.InvariantCulture), x.ReceivedAtUtc, status, canRequest && status == "none", x.ContributorKind);
        }).ToArray();
        return Results.Ok(new OrganizationReceiptPage(items, matches.Count > PageSize));
    }
}
