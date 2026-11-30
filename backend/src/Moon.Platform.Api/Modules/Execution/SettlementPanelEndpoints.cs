using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record SettlementPanelStatus(Guid ProjectId, string Title, string Status, Guid? ReportAuditId = null,
    bool CanSubmitEvidence = false, bool CanVerify = false);
public sealed record SubmitCorrectedSettlement(Guid ReportId, string ReportDigest, Guid CommandId);
public sealed record ConfirmCorrectedSettlement(Guid ReportAuditId, Guid CommandId);

public static class SettlementPanelEndpoints
{
    public static void MapSettlementPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/settlements", OrganizationAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/settlement", MoonAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/settlements/{projectId:guid}", SubmitAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/admin-panel/projects/{projectId:guid}/settlement/verify", ConfirmAsync).RequireAuthorization();
    }

    public static async Task<IResult> OrganizationAsync(Guid organizationId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.settlement.record", ct);
        if (!auth.Allowed)
            return Results.Forbid();

        var organizationKey = organizationId.ToString("D");
        var reportProjects = db.AuditEvents.AsNoTracking().Where(x => x.OrganizationId == organizationKey
            && x.Action == DirectFinancialSettlement.ReportAction).Select(x => x.ProjectId);
        var completedProjects = db.AuditEvents.AsNoTracking().Where(x => x.Action == "execution.operational_closed"
            && x.SubjectType == "project").Select(x => x.ProjectId);
        var projects = await db.ProjectReceivingOrganizations.AsNoTracking()
            .Where(x => x.RegisteredOrganizationId == organizationId
                && (reportProjects.Contains(x.ProjectId.ToString()) || completedProjects.Contains(x.ProjectId.ToString())))
            .OrderBy(x => x.ProjectId).Select(x => x.ProjectId).ToListAsync(ct);

        var result = new List<SettlementPanelStatus>(projects.Count);
        foreach (var project in projects)
            result.Add(await ReadAsync(db, project, organizationId, Admission(context) is not null, false, ct));
        return Results.Ok(result);
    }

    public static async Task<IResult> MoonAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller, "moon", null, "finance.settlement.verify", ct);
        if (!auth.Allowed)
            return Results.Forbid();

        var receiving = await db.ProjectReceivingOrganizations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (receiving is null)
            return Results.NotFound();
        return Results.Ok(await ReadAsync(db, projectId, receiving.RegisteredOrganizationId, false, Admission(context) is not null, ct));
    }

    public static async Task<IResult> SubmitAsync(Guid organizationId, Guid projectId, SubmitCorrectedSettlement input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = await AuthorizeActionAsync(db, caller, projectId, organizationId, ct);
        if (identity.Error is not null) return identity.Error;
        var admission = Admission(context);
        if (admission is null) return EvidenceUnavailable();

        var command = new RecordSettlementReportCommand(identity.Identity!, input.ReportId, input.ReportDigest, input.CommandId);
        var result = identity.HasOriginalReport
            ? await new DirectCorrectedSettlement(db, admission).RecordAsync(caller, command, ct)
            : await new DirectFinancialSettlement(db, admission).RecordAsync(caller, command, ct);
        return ActionResult(result);
    }

    public static async Task<IResult> ConfirmAsync(Guid projectId, ConfirmCorrectedSettlement input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var identity = await AuthorizeActionAsync(db, caller, projectId, null, ct);
        if (identity.Error is not null) return identity.Error;
        var admission = Admission(context);
        if (admission is null) return EvidenceUnavailable();

        var command = new VerifySettlementReportCommand(identity.Identity!, input.ReportAuditId, input.CommandId);
        var result = identity.OriginalReportAuditId == input.ReportAuditId
            ? await new DirectFinancialSettlement(db, admission).VerifyAsync(caller, command, ct)
            : await new DirectCorrectedSettlement(db, admission).VerifyAsync(caller, command, ct);
        return ActionResult(result);
    }

    private sealed record ActionContext(ExecutionPaymentIdentity? Identity, IResult? Error = null, Guid? OriginalReportAuditId = null)
    {
        public bool HasOriginalReport => OriginalReportAuditId.HasValue;
    }

    private static async Task<ActionContext> AuthorizeActionAsync(
        MoonDbContext db, ClaimsPrincipal caller, Guid projectId, Guid? organizationId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var authority = new ScopedCapabilityService(db);
        var authorized = organizationId is Guid org
            ? await authority.AuthorizeAsync(caller, PrincipalDesignationHistory.OrganizationScope(org), org, "finance.settlement.record", ct)
            : await authority.AuthorizeAsync(caller, "moon", null, "finance.settlement.verify", ct);
        if (!authorized.Allowed) return new(null, Results.Forbid());

        var receiving = await db.ProjectReceivingOrganizations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (receiving is null || (organizationId.HasValue && organizationId != receiving.RegisteredOrganizationId))
            return new(null, Results.NotFound());

        var reports = await OriginalReportsAsync(db, projectId, ct);
        var identity = reports.Count == 0 && organizationId.HasValue
            ? await ReadStartIdentityAsync(db, projectId, receiving.RegisteredOrganizationId, ct)
            : reports.Count == 1 ? ParseReport(reports[0].AfterJson)?.Snapshot?.Identity : null;
        if (identity is null || identity.ProjectId != projectId || identity.OrganizationId != receiving.RegisteredOrganizationId)
            return new(null, Results.Conflict(new { code = "settlement_history_unresolved" }));

        return new(identity, OriginalReportAuditId: reports.Count == 1 ? reports[0].Id : null);
    }

    private static async Task<ExecutionPaymentIdentity?> ReadStartIdentityAsync(
        MoonDbContext db, Guid projectId, Guid organizationId, CancellationToken ct)
    {
        var key = projectId.ToString("D");
        var starts = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key && row.SubjectId == key
            && row.SubjectType == "project" && row.Action == "execution.start.authorized").Take(2).ToListAsync(ct);
        if (starts.Count != 1) return null;
        try
        {
            using var document = JsonDocument.Parse(starts[0].AfterJson ?? "null");
            var start = document.RootElement;
            if (start.GetProperty("RegisteredOrganizationId").GetGuid() != organizationId) return null;
            var digest = start.GetProperty("PlanDigest").GetString();
            if (!ApprovedReportingBoundary.ValidDigest(digest)) return null;
            return new(projectId, start.GetProperty("VersionId").GetGuid(), digest!,
                start.GetProperty("AssociationId").GetGuid(), organizationId, starts[0].Id);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }

    private static IDirectSettlementAdmission? Admission(HttpContext context)
    {
        var providers = context.RequestServices?.GetServices<IDirectSettlementAdmission>().Take(2).ToArray();
        return providers is { Length: 1 } ? providers[0] : null;
    }

    private static IResult EvidenceUnavailable() =>
        Results.Json(new { code = "settlement_evidence_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult ActionResult(DirectSettlementResult result) => result.Code switch
    {
        "reported" or "verified" => Results.Ok(result),
        "invalid_settlement_command" => Results.BadRequest(result),
        "organization_settlement_authority_required" or "moon_settlement_authority_required" => Results.Forbid(),
        _ => Results.Conflict(result)
    };

    private static Task<List<AuditEvent>> OriginalReportsAsync(MoonDbContext db, Guid projectId,
        CancellationToken ct)
    {
        var key = projectId.ToString("D");
        return db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == key
            && x.Action == DirectFinancialSettlement.ReportAction).Take(2).ToListAsync(ct);
    }

    private static DirectSettlementReport? ParseReport(string? json)
    {
        try { return JsonSerializer.Deserialize<DirectSettlementReport>(json ?? "null"); }
        catch (JsonException) { return null; }
    }

    private static async Task<SettlementPanelStatus> ReadAsync(MoonDbContext db, Guid projectId, Guid organizationId,
        bool submissionEnabled, bool verificationEnabled, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var reportRows = await OriginalReportsAsync(db, projectId, ct);
        if (reportRows.Count == 0)
        {
            var start = await ReadStartIdentityAsync(db, projectId, organizationId, ct);
            var startVersionId = start?.VersionId ?? Guid.Empty;
            var initialTitle = await db.ProjectVersions.AsNoTracking().Where(x => x.ProjectId == projectId)
                .OrderByDescending(x => x.Id == startVersionId)
                .ThenBy(x => x.VersionNumber).Select(x => x.Title).FirstOrDefaultAsync(ct) ?? "";
            var canRecord = submissionEnabled && start is not null
                && await DirectFinancialSettlement.CanRecordAsync(db, start, ct);
            return new(projectId, initialTitle, "not_recorded", CanSubmitEvidence: canRecord);
        }
        if (reportRows.Count != 1) return new(projectId, "", "requires_review");

        var baseline = ParseReport(reportRows[0].AfterJson);
        if (baseline?.Snapshot?.Identity is not { } identity
            || identity.ProjectId != projectId || identity.OrganizationId != organizationId)
            return new(projectId, "", "requires_review");

        var title = await db.ProjectVersions.AsNoTracking().Where(x => x.ProjectId == projectId && x.Id == identity.VersionId)
            .Select(x => x.Title).SingleOrDefaultAsync(ct) ?? "";
        var corrected = await DirectCorrectedSettlement.ReadCurrentAsync(db, identity, ct);
        var ordinary = corrected.Code == "settlement_not_recorded"
            ? await DirectFinancialSettlement.ReadCurrentAsync(db, identity, ct) : null;
        var status = corrected.Code switch
        {
            "verified" => "corrected_verified",
            "reported" => "corrected_reported",
            "settlement_not_recorded" when ordinary?.Code == "verified" => "verified",
            "settlement_not_recorded" when ordinary?.Code == "reported" => "reported",
            _ => "requires_review"
        };
        var pendingAuditId = corrected.Code == "reported" ? corrected.AuditId
            : ordinary?.Code == "reported" ? ordinary.AuditId : null;
        var canSubmit = submissionEnabled && status == "requires_review"
            && await DirectCorrectedSettlement.CanRecordAsync(db, identity, ct);
        return new(projectId, title, status, verificationEnabled ? pendingAuditId : null,
            canSubmit, verificationEnabled && pendingAuditId.HasValue);
    }
}
