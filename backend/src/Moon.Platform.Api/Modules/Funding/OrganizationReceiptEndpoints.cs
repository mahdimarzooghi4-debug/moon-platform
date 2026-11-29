using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OrganizationReceiptItem(Guid ReceiptId, Guid ProjectId, string ProjectTitle, string AmountRial,
    DateTimeOffset ReceivedAtUtc, string CorrectionStatus, bool CanRequestCorrection = false);

public sealed record OrganizationReceiptPage(IReadOnlyList<OrganizationReceiptItem> Items, bool HasNextPage);

public static class OrganizationReceiptEndpoints
{
    private const int PageSize = 30;

    public static void MapOrganizationReceiptEndpoints(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/receipts", ListAsync).RequireAuthorization();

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
            select new { receipt.Id, receipt.ProjectId, version.Title, receipt.AmountRial, receipt.ReceivedAtUtc })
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
                x.AmountRial.ToString(CultureInfo.InvariantCulture), x.ReceivedAtUtc, status, canRequest && status == "none");
        }).ToArray();
        return Results.Ok(new OrganizationReceiptPage(items, matches.Count > PageSize));
    }
}
