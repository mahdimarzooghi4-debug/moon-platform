using System.Text.Json;
using Moon.Platform.Api.Common.Auditing;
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
    string? CorrectedReceiptsRial=null,string? CorrectedPayoutsRial=null,int? ApprovedCorrectionCount=null,
    IReadOnlyList<AdminProjectContribution>? Contributions=null);

public sealed record AdminProjectContribution(Guid ReceiptId, string Kind, string? Contributor,
    string AmountRial, DateTimeOffset ReceivedAtUtc);

public sealed record StartupFinanceCorrection(string Kind, string OriginalRial, string CorrectedRial);
public sealed record StartupProjectFinanceView(string Status, string? ReceiptsRial = null, string? PayoutsRial = null,
    IReadOnlyList<StartupFinanceCorrection>? Corrections = null, string? OrganizationName = null, string? FeeToman = null);

public static class AdminProjectFinanceEndpoints
{
    public static void MapAdminProjectFinanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/fee", ReadFeeAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/admin-panel/projects/{projectId:guid}/fee", RecordFeeAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/finance", ReadAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/finance", ReadStartupAsync).RequireAuthorization();
    }

    private static async Task<IResult> ReadStartupAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeStartupReportAsync(caller, projectId, ct))
            return Results.Forbid();

        await LockProjectAsync(db, projectId, ct);
        var (view, amounts) = await ReadProjectAsync(db, projectId, ct);
        return Results.Ok(new StartupProjectFinanceView(view.Status, view.CorrectedReceiptsRial, view.CorrectedPayoutsRial,
            view.Status == "recorded" ? amounts?.Corrections.Select(c => new StartupFinanceCorrection(
                c.Baseline.Target.Kind, Format(c.Baseline.OriginalAmountRial), Format(c.CorrectedAmountRial))).ToArray() : null, view.OrganizationName, await ReadFeeAmountAsync(db, projectId, ct)));
    }

    private const string FeeAction = "project.fee.record";
    private sealed record ProjectFeeInput(string? AmountToman);
    private sealed record ProjectFee(string? AmountToman);

    private static async Task<string?> ReadFeeAmountAsync(MoonDbContext db, Guid projectId, CancellationToken ct)
    {
        var key = projectId.ToString();
        var value = await db.AuditEvents.AsNoTracking()
            .Where(item => item.Action == FeeAction && item.SubjectType == "project" && item.SubjectId == key)
            .Select(item => item.AfterJson).SingleOrDefaultAsync(ct);
        return value is null ? null : JsonSerializer.Deserialize<ProjectFee>(value)?.AmountToman;
    }

    private static async Task<IResult> ReadFeeAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await new ScopedCapabilityService(db).AuthorizeAsync(caller, "moon", null, FeeAction, ct)).Allowed)
            return Results.Forbid();
        if (!await db.Projects.AsNoTracking().AnyAsync(row => row.Id == projectId, ct))
            return Results.NotFound();
        return Results.Ok(new ProjectFee(await ReadFeeAmountAsync(db, projectId, ct)));
    }

    private static async Task<IResult> RecordFeeAsync(Guid projectId, ProjectFeeInput input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!long.TryParse(input.AmountToman, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            return Results.BadRequest(new { code = "invalid_fee_amount" });
        var subject = caller.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject)) return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await new ScopedCapabilityService(db).AuthorizeAsync(caller, "moon", null, FeeAction, ct)).Allowed)
            return Results.Forbid();
        await LockProjectAsync(db, projectId, ct);
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(row => row.Id == projectId, ct);
        if (project is null) return Results.NotFound();

        var normalized = amount.ToString(CultureInfo.InvariantCulture);
        var prior = await ReadFeeAmountAsync(db, projectId, ct);
        if (prior is not null)
            return prior == normalized ? Results.Ok(new ProjectFee(prior)) : Results.Conflict(new { code = "project_fee_already_recorded" });

        var result = new ProjectFee(normalized);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, FeeAction, "project", projectId.ToString(),
            context.TraceIdentifier, OrganizationId: project.OrganizationId.ToString(), ProjectId: projectId.ToString(),
            AfterJson: JsonSerializer.Serialize(result)), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(result);
    }

    public static async Task<IResult> ReadAsync(Guid projectId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=new ScopedCapabilityService(db);
        if(!(await auth.AuthorizeAsync(caller,"moon",null,"finance.correction.approve",ct)).Allowed
            &&!(await auth.AuthorizeAsync(caller,"moon",null,"finance.settlement.verify",ct)).Allowed)
            return Results.Forbid();
        await LockProjectAsync(db, projectId, ct);
        if (!await db.Projects.AsNoTracking().AnyAsync(x => x.Id == projectId, ct)) return Results.NotFound();
        var (view, _) = await ReadProjectAsync(db, projectId, ct);
        var receipts = await db.Database.SqlQuery<ContributionReceiptRow>($"""
            SELECT r."Id" AS "ReceiptId", r."ContributorKind" AS "Kind",
                CASE WHEN r."ContributorKind" = 'COMPANY' THEN company."Name"
                     WHEN contact."Mobile" ~ '^09[0-9]{{9}}(MoonDbContext db, Guid projectId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);

    private static async Task<(AdminProjectFinanceView View, CorrectedProjectAmounts? Amounts)> ReadProjectAsync(
        MoonDbContext db, Guid projectId, CancellationToken ct)
    {
        var receiving=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(receiving is null)return (new(projectId, null, null, "not_assigned"), null);
        var organization=await db.Organizations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==receiving.RegisteredOrganizationId,ct);
        if(organization is null||organization.Type is not ("supervisor" or "emdad"))
            return (new(projectId, null, null, "requires_review"), null);
        var projection=await DirectFinancialCorrectionProjection.ReadLockedAsync(db,projectId,organization.Id,ct);
        if(projection.Code!="projected"||projection.Amounts is not { } amount)
            return (new(projectId, organization.Id, organization.Name,
                projection.Code == "correction_approval_pending" ? "correction_pending" : "requires_review"), null);
        // Zero in a sum of no recorded rows is not an attestation of no bank
        // activity. Distinguish an empty register from a populated projection.
        var key=projectId.ToString("D");
        var hasRows=await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==key
                &&x.Action==Moon.Platform.Api.Modules.Execution.DirectExecutionPayments.PaymentAction,ct);
        if(!hasRows)return (new(projectId, organization.Id, organization.Name, "no_records"), null);
        return (new(projectId, organization.Id, organization.Name, "recorded",
            Format(amount.OriginalReceiptsRial),Format(amount.OriginalPayoutsRial),Format(amount.CorrectedReceiptsRial),
            Format(amount.CorrectedPayoutsRial),amount.Corrections.Count), amount);
    }
    private static string Format(decimal amount)=>amount.ToString("0",CultureInfo.InvariantCulture);
}
 AND LENGTH(contact."Mobile") = 11 AND NULLIF(BTRIM(contact."SourceRef"), '') IS NOT NULL
                     THEN '۰۹•••••' || RIGHT(contact."Mobile", 4)
                END AS "Contributor",
                r."AmountRial", r."ReceivedAtUtc"
            FROM moon.direct_funding_receipts r
            LEFT JOIN moon.organizations company ON r."ContributorKind" = 'COMPANY'
                AND company."Id" = r."ContributorRef" AND company."Type" = 'company'
            LEFT JOIN moon.individual_receipt_contacts contact ON r."ContributorKind" = 'INDIVIDUAL'
                AND contact."ReceiptId" = r."Id"
            WHERE r."ProjectId" = {projectId} AND r."AmountRial" > 0
                AND r."ContributorKind" IN ('INDIVIDUAL', 'COMPANY')
            """).OrderByDescending(row => row.ReceivedAtUtc).ThenByDescending(row => row.ReceiptId)
            .ToListAsync(ct);
        return Results.Ok(view with { Contributions = receipts.Select(row =>
            new AdminProjectContribution(row.ReceiptId, row.Kind, row.Contributor,
                Format(row.AmountRial), row.ReceivedAtUtc)).ToArray() });
    }

    private sealed class ContributionReceiptRow
    {
        public Guid ReceiptId { get; set; }
        public string Kind { get; set; } = "";
        public string? Contributor { get; set; }
        public long AmountRial { get; set; }
        public DateTimeOffset ReceivedAtUtc { get; set; }
    }

    private static Task<int> LockProjectAsync(MoonDbContext db, Guid projectId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);

    private static async Task<(AdminProjectFinanceView View, CorrectedProjectAmounts? Amounts)> ReadProjectAsync(
        MoonDbContext db, Guid projectId, CancellationToken ct)
    {
        var receiving=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(receiving is null)return (new(projectId, null, null, "not_assigned"), null);
        var organization=await db.Organizations.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==receiving.RegisteredOrganizationId,ct);
        if(organization is null||organization.Type is not ("supervisor" or "emdad"))
            return (new(projectId, null, null, "requires_review"), null);
        var projection=await DirectFinancialCorrectionProjection.ReadLockedAsync(db,projectId,organization.Id,ct);
        if(projection.Code!="projected"||projection.Amounts is not { } amount)
            return (new(projectId, organization.Id, organization.Name,
                projection.Code == "correction_approval_pending" ? "correction_pending" : "requires_review"), null);
        // Zero in a sum of no recorded rows is not an attestation of no bank
        // activity. Distinguish an empty register from a populated projection.
        var key=projectId.ToString("D");
        var hasRows=await db.DirectFundingReceipts.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct)
            ||await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.ProjectId==key
                &&x.Action==Moon.Platform.Api.Modules.Execution.DirectExecutionPayments.PaymentAction,ct);
        if(!hasRows)return (new(projectId, organization.Id, organization.Name, "no_records"), null);
        return (new(projectId, organization.Id, organization.Name, "recorded",
            Format(amount.OriginalReceiptsRial),Format(amount.OriginalPayoutsRial),Format(amount.CorrectedReceiptsRial),
            Format(amount.CorrectedPayoutsRial),amount.Corrections.Count), amount);
    }
    private static string Format(decimal amount)=>amount.ToString("0",CultureInfo.InvariantCulture);
}
