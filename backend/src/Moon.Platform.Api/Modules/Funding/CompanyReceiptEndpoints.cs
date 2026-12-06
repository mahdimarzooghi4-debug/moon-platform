using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record CompanyReceiptAttribution(Guid ReceiptId, Guid CompanyId, Guid ProjectId, Guid AssociationId);
public sealed record CompanyReceiptItem(Guid ReceiptId, Guid ProjectId, string ProjectTitle, string OrganizationName,
    string AmountRial, DateTimeOffset ReceivedAtUtc, string CorrectionStatus);
public sealed record CompanyReceiptPage(IReadOnlyList<CompanyReceiptItem> Items, bool HasNextPage);

public static class CompanyReceiptEndpoints
{
    public const string AttributionAction = "funding.direct_receipt.company_attributed";
    private const int PageSize = 25;
    // Bounded complete snapshot; never silently truncate a financial report.
    private const int ReportLimit = 5000;

    public static void MapCompanyReceiptEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/company-panel/receipts", ListAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/company-panel/receipts/{receiptId:guid}", DetailAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/company-panel/financial-report", ReportAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/company-panel/access-status", AccessStatusAsync).RequireAuthorization();
    }

    public static Task<IResult> ListAsync(int? page, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct) => ReadAsync(page,null,caller,context,db,ct);

    public static Task<IResult> DetailAsync(Guid receiptId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct) => ReadAsync(1,receiptId,caller,context,db,ct);

    public static Task<IResult> ReportAsync(ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
        => ReadAsync(1, null, caller, context, db, ct, report: true);

    private static async Task<IResult> ReadAsync(int? page, Guid? receiptId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct, bool report = false)
    {
        context.Response.Headers.CacheControl = "no-store";
        var number = page ?? 1;
        if (number < 1 || number > int.MaxValue / PageSize) return Results.BadRequest(new { code = "invalid_page" });
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var companyId = await ResolveCompanyAsync(db, caller, ct);
        if (companyId is null) return Results.Forbid();

        var companyKey = companyId.Value.ToString("D");
        var limit = report ? ReportLimit : PageSize;
        var rows = await (
            from attribution in db.AuditEvents.AsNoTracking()
            join receipt in db.DirectFundingReceipts.AsNoTracking() on attribution.SubjectId equals receipt.Id.ToString()
            join association in db.ProjectReceivingOrganizations.AsNoTracking() on receipt.ProjectId equals association.ProjectId
            join organization in db.Organizations.AsNoTracking() on receipt.OrganizationId equals organization.Id
            join version in db.ProjectVersions.AsNoTracking() on receipt.ProjectVersionId equals version.Id
            where (!receiptId.HasValue || receipt.Id == receiptId.Value) && attribution.Action == AttributionAction && attribution.SubjectType == "direct_receipt"
                && attribution.OrganizationId == companyKey && attribution.ProjectId == receipt.ProjectId.ToString()
                && attribution.CorrelationId == receipt.CommandId.ToString() && attribution.ActorSubject == receipt.ActorSubject
                && receipt.ContributorKind == "COMPANY" && receipt.ContributorRef == companyId
                && association.AssociationId == receipt.AssociationId && association.RegisteredOrganizationId == receipt.OrganizationId
                && version.ProjectId == receipt.ProjectId
            orderby receipt.ReceivedAtUtc descending, receipt.Id descending
            select new { receipt.Id, receipt.ProjectId, version.Title, OrganizationName = organization.Name, receipt.AmountRial,
                receipt.ReceivedAtUtc, receipt.AssociationId, receipt.OrganizationId, attribution.AfterJson })
            .Skip((number - 1) * PageSize).Take(limit + 1).ToListAsync(ct);
        if (report)
        {
            if (rows.Count > ReportLimit) return Results.Conflict(new { code = "company_report_limit_exceeded" });
            // Every company-attributed direct receipt must have a matching verified row.
            // Missing association/attribution, or a duplicate, cannot become an incomplete total.
            var expectedCount = await db.DirectFundingReceipts.AsNoTracking().CountAsync(x =>
                x.ContributorRef == companyId && x.ContributorKind == "COMPANY", ct);
            if (expectedCount != rows.Count) return Results.Conflict(new { code = "company_receipt_history_unverified" });
        }
        var selected = rows.Take(limit).ToArray();
        var receiptKeys = selected.Select(x => DirectFinancialCorrection.Receipt + ":" + x.Id.ToString("D")).ToArray();
        var corrections = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == "direct_financial_correction"
            && receiptKeys.Contains(x.SubjectId)
            && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction))
            .Select(x => new { x.SubjectId, x.OrganizationId, x.ProjectId, x.Action }).ToListAsync(ct);
        var items = new List<CompanyReceiptItem>(selected.Length);
        var receiptIds = new HashSet<Guid>();
        foreach (var row in selected)
        {
            var expected = new CompanyReceiptAttribution(row.Id, companyId.Value, row.ProjectId, row.AssociationId);
            if (!receiptIds.Add(row.Id) || row.AmountRial <= 0 || !MatchesAttribution(row.AfterJson, expected))
                return Results.Conflict(new { code = "company_receipt_history_unverified" });

            var correctionKey = DirectFinancialCorrection.Receipt + ":" + row.Id.ToString("D");
            var statuses = corrections.Where(x => x.SubjectId == correctionKey
                && x.OrganizationId == row.OrganizationId.ToString("D") && x.ProjectId == row.ProjectId.ToString("D"))
                .Select(x => x.Action).ToArray();
            var status = statuses.Contains(DirectFinancialCorrection.ApprovalAction) ? "approved"
                : statuses.Contains(DirectFinancialCorrection.RequestAction) ? "pending" : "none";
            items.Add(new(row.Id, row.ProjectId, row.Title, row.OrganizationName,
                row.AmountRial.ToString(CultureInfo.InvariantCulture), row.ReceivedAtUtc, status));
        }
        if(receiptId.HasValue)
        {
            if(items.Count==0)return Results.NotFound();
            if(items.Count!=1)return Results.Conflict(new{code="company_receipt_history_unverified"});
            return Results.Ok(items[0]);
        }
        if (report) return Results.Ok(new { items, snapshotAtUtc = DateTimeOffset.UtcNow });
        return Results.Ok(new CompanyReceiptPage(items, rows.Count > PageSize));
    }

    internal static bool MatchesAttribution(string? json, CompanyReceiptAttribution expected)
    {
        try { return JsonSerializer.Deserialize<CompanyReceiptAttribution>(json ?? "null") == expected; }
        catch (JsonException) { return false; }
    }

    internal static async Task<Guid?> ResolveCompanyAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct)
        => (await InspectCompanyAsync(db, caller, ct)).CompanyId;

    public static async Task<IResult> AccessStatusAsync(ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var result = await InspectCompanyAsync(db, caller, ct);
        // Self-only diagnostic; no organization IDs, membership counts, subjects or other users.
        return Results.Ok(new { code = result.Code });
    }

    internal static async Task<(Guid? CompanyId, string Code)> InspectCompanyAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct)
    {
        if (caller.Identity?.IsAuthenticated != true) return (null, "authentication_required");
        var subjects = caller.FindAll("sub").Select(x => x.Value).ToArray();
        if (subjects.Length != 1 || string.IsNullOrWhiteSpace(subjects[0]) || subjects[0].Length > 200)
            return (null, "invalid_identity");

        var subject = subjects[0];
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.ExternalSubject == subject && x.IsActive, ct))
            return (null, "active_identity_required");
        if (!caller.HasClaim("roles", SystemRoles.Company)) return (null, "company_token_role_missing");
        var contexts = await (
            from account in db.Users.AsNoTracking()
            join member in db.Memberships.AsNoTracking() on account.Id equals member.UserId
            join organization in db.Organizations.AsNoTracking() on member.OrganizationId equals organization.Id
            join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
            where account.ExternalSubject == subject && account.IsActive && member.IsActive
                && organization.Type == "company" && organization.Status == "active"
                && role.Id == SystemRoles.CompanyId && role.Code == SystemRoles.Company
            select new { organization.Id, UserId = account.Id }).Distinct().Take(2).ToListAsync(ct);
        if (contexts.Count != 1) return (null, "company_membership_unverified");

        var scope = contexts[0];
        var activeUsers = await (
            from member in db.Memberships.AsNoTracking()
            join account in db.Users.AsNoTracking() on member.UserId equals account.Id
            where member.OrganizationId == scope.Id && member.RoleId == SystemRoles.CompanyId && member.IsActive && account.IsActive
            select account.Id).Distinct().Take(2).ToListAsync(ct);
        return activeUsers.Count == 1 && activeUsers[0] == scope.UserId
            ? (scope.Id, "allowed") : (null, "company_single_account_conflict");
    }
}
