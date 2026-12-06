using Moon.Platform.Api.Modules.Funding;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record OrganizationProjectEntry(Guid ProjectId, string Title, string Status, DateTimeOffset AssignedAtUtc, bool CanRecordPayout = false, bool CanReadPayoutDestination = false);
public sealed record SubmitOrganizationPayout(Guid EvidenceId, Guid CommandId, Guid? AdvanceAuditId, int? StageSequence);
public sealed record OrganizationPayoutEntry(Guid AuditId, Guid ProjectId, string Title, string AmountRial,
    DateTimeOffset PaidAtUtc, bool IsAdvance, int? StageSequence, string CorrectionStatus = "none", bool CanRequestCorrection = false);
public sealed record OrganizationStoppedEntry(Guid ProjectId, string Title, DateTimeOffset StoppedAtUtc,
    string ReconciliationStatus, int? ShareCount, int? RecordedReturns, int? RecordedTransfers,
    bool CanReconcile = false, IReadOnlyList<OrganizationDispositionOption>? DispositionOptions = null);
public sealed record OrganizationDispositionOption(Guid StopAuditId, Guid ReconciliationAuditId, Guid InstructionAuditId,
    Guid? SelectionAuditId, Guid? ReservationAuditId, Guid? DestinationProjectId, string AmountRial);
public sealed record OrganizationActivityPage<T>(IReadOnlyList<T> Items, bool HasNextPage);

public static class OrganizationProjectActivityEndpoints
{
    private const string Started = "execution.start.authorized";
    private const string Stopped = "execution.project.stopped";
    private const string OperationallyClosed = "execution.operational_closed";
    private const int PageSize = 30;

    public static void MapOrganizationProjectActivityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects", ListProjectsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/payouts", ListPayoutsAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/projects/{projectId:guid}/payout-destination", ReadPayoutDestinationAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/projects/{projectId:guid}/payouts", RecordPayoutAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/stopped-projects", ListStoppedAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/stopped-projects/{projectId:guid}/reconcile",
            ReconcileStoppedAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/stopped-projects/{projectId:guid}/dispositions",
            RecordStoppedDispositionAsync).RequireAuthorization();
    }

    public static async Task<IResult> ListProjectsAsync(Guid organizationId, int? page, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct, Guid? projectId = null)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!TryPage(page, out var offset)) return Results.BadRequest(new { code = "invalid_page" });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = new ScopedCapabilityService(db);
        var scope = PrincipalDesignationHistory.OrganizationScope(organizationId);
        var payoutAuthority = await auth.AuthorizeAsync(caller, scope, organizationId, "finance.payout.record", ct);
        if (!payoutAuthority.Allowed && !(await auth.AuthorizeAsync(caller, scope, organizationId, "finance.receipt.verify", ct)).Allowed)
            return Results.Forbid();
        var payoutEnabled = payoutAuthority.Allowed && PaymentAdmission(context) is not null;

        var projects = await (
            from assignment in db.ProjectReceivingOrganizations.AsNoTracking()
            join project in db.Projects.AsNoTracking() on assignment.ProjectId equals project.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Number = project.CurrentVersionNumber }
                equals new { version.ProjectId, Number = version.VersionNumber }
            where assignment.RegisteredOrganizationId == organizationId
                && (!projectId.HasValue || project.Id == projectId.Value)
            orderby assignment.SelectedAtUtc descending, project.Id descending
            select new { project.Id, project.Status, version.Title, assignment.SelectedAtUtc })
            .Skip(offset).Take(PageSize + 1).ToListAsync(ct);

        var selected = projects.Take(PageSize).ToArray();
        var keys = selected.Select(x => x.Id.ToString("D")).ToArray();
        var lifecycle = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId != null
                && keys.Contains(x.ProjectId) && x.SubjectType == "project" && x.SubjectId == x.ProjectId
                && (x.Action == Started || x.Action == Stopped || x.Action == OperationallyClosed))
            .Select(x => new { x.ProjectId, x.Action }).ToListAsync(ct);
        var byProject = lifecycle.ToLookup(x => x.ProjectId!, x => x.Action, StringComparer.Ordinal);

        var items = selected.Select(project =>
        {
            var actions = byProject[project.Id.ToString("D")].ToHashSet(StringComparer.Ordinal);
            var status = actions.Contains(Stopped) ? "stopped"
                : actions.Contains(OperationallyClosed) ? "operationally_closed"
                : actions.Contains(Started) ? "started" : project.Status;
            return new OrganizationProjectEntry(project.Id, project.Title, status, project.SelectedAtUtc,
                payoutEnabled && status == "started", payoutAuthority.Allowed && status == "started");
        }).ToArray();
        return Results.Ok(new OrganizationActivityPage<OrganizationProjectEntry>(items, projects.Count > PageSize));
    }

    private static async Task<IResult> ReadPayoutDestinationAsync(Guid organizationId, Guid projectId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.payout.record", ct);
        if (!auth.Allowed) return Results.Forbid();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        if (!await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(row =>
            row.ProjectId == projectId && row.RegisteredOrganizationId == organizationId, ct))
            return Results.NotFound();

        var identity = await ExecutionStartIdentity.ReadAsync(db, projectId, organizationId, ct);
        var projectKey = projectId.ToString("D");
        var closed = await db.AuditEvents.AsNoTracking().AnyAsync(row => row.ProjectId == projectKey
            && row.SubjectType == "project" && row.SubjectId == projectKey
            && (row.Action == Stopped || row.Action == OperationallyClosed), ct);
        if (identity is null || closed)
            return Results.Conflict(new { code = "payout_destination_unavailable" });

        var startup = await (from project in db.Projects.AsNoTracking()
            join organization in db.Organizations on project.OrganizationId equals organization.Id
            where project.Id == projectId && organization.Type == "startup" && organization.Status == "active"
            select new { organization.Id, organization.Name }).SingleOrDefaultAsync(ct);
        if (startup is null) return Results.NotFound();

        var sheba = await db.Database.SqlQuery<string>($"""
            SELECT "Sheba" AS "Value" FROM moon.startup_bank_accounts WHERE "OrganizationId" = {startup.Id}
            """).SingleOrDefaultAsync(ct);
        return Results.Ok(new { startupName = startup.Name, sheba });
    }

    public static async Task<IResult> RecordPayoutAsync(Guid organizationId, Guid projectId, SubmitOrganizationPayout input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        ExecutionPaymentIdentity? identity;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
                PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.payout.record", ct);
            if (!auth.Allowed) return Results.Forbid();
            if (!await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(row =>
                row.ProjectId == projectId && row.RegisteredOrganizationId == organizationId, ct))
                return Results.NotFound();
            identity = await ExecutionStartIdentity.ReadAsync(db, projectId, organizationId, ct);
        }
        if (identity is null) return Results.Conflict(new ExecutionPaymentResult("execution_baseline_unverified"));
        var admission = PaymentAdmission(context);
        if (admission is null)
            return Results.Json(new ExecutionPaymentResult("payout_evidence_source_unavailable"), statusCode: 503);

        var result = await new DirectExecutionPayments(db, admission).RecordAsync(caller,
            new(identity, input.AdvanceAuditId, input.StageSequence, input.EvidenceId, input.CommandId), ct);
        return result.Code switch
        {
            "recorded" => Results.Ok(result),
            "invalid_payment_command" => Results.BadRequest(result),
            "payout_authority_required" => Results.Forbid(),
            _ => Results.Conflict(result)
        };
    }

    private static IExecutionPaymentAdmission? PaymentAdmission(HttpContext context)
    {
        var providers = context.RequestServices?.GetServices<IExecutionPaymentAdmission>().Take(2).ToArray();
        return providers is { Length: 1 } ? providers[0] : null;
    }

    public static async Task<IResult> ListPayoutsAsync(Guid organizationId, int? page, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!TryPage(page, out var offset)) return Results.BadRequest(new { code = "invalid_page" });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.payout.record", ct);
        if (!auth.Allowed) return Results.Forbid();

        var canRequest = FinancialCorrectionPanelEndpoints.Admission(context) is not null && (await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.correction.request", ct)).Allowed;
        var organizationKey = organizationId.ToString("D");
        var rows = await (
            from row in db.AuditEvents.AsNoTracking()
            join assignment in db.ProjectReceivingOrganizations.AsNoTracking() on row.ProjectId equals assignment.ProjectId.ToString()
            join project in db.Projects.AsNoTracking() on assignment.ProjectId equals project.Id
            where assignment.RegisteredOrganizationId == organizationId && row.OrganizationId == organizationKey
                && row.Action == DirectExecutionPayments.PaymentAction && row.SubjectType == "execution_bank_transaction"
            orderby row.OccurredAtUtc descending, row.Id descending
            select new { row.Id, row.AfterJson, row.SubjectId, assignment.ProjectId, assignment.AssociationId, project.OrganizationId })
            .Skip(offset).Take(PageSize + 1).ToListAsync(ct);

        var payments = new List<(Guid AuditId, RecordedExecutionPayment Payment)>();
        foreach (var row in rows.Take(PageSize))
        {
            var payment = ParsePayment(row.AfterJson);
            if (payment?.Identity is not { } identity || identity.OrganizationId != organizationId
                || identity.AssociationId != row.AssociationId || identity.ProjectId != row.ProjectId
                || payment.StartupOrganizationId != row.OrganizationId || payment.TransactionFingerprint != row.SubjectId
                || !ApprovedReportingBoundary.ValidDigest(row.SubjectId) || payment.AmountRial <= 0)
                return Results.Conflict(new { code = "payout_history_unverified" });
            payments.Add((row.Id, payment));
        }

        var versionIds = payments.Select(x => x.Payment.Identity.VersionId).Distinct().ToArray();
        var versions = await db.ProjectVersions.AsNoTracking().Where(x => versionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.ProjectId, x.Title }).ToDictionaryAsync(x => x.Id, ct);
        var correctionKeys = payments.Select(x => DirectFinancialCorrection.Payout + ":" + x.AuditId.ToString("D")).ToArray();
        var correctionRows = await db.AuditEvents.AsNoTracking().Where(x => x.OrganizationId == organizationKey
            && x.SubjectType == "direct_financial_correction" && correctionKeys.Contains(x.SubjectId)
            && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction))
            .Select(x => new { x.SubjectId, x.ProjectId, x.Action }).ToListAsync(ct);
        var items = new List<OrganizationPayoutEntry>(payments.Count);
        foreach (var (auditId, payment) in payments)
        {
            if (!versions.TryGetValue(payment.Identity.VersionId, out var version) || version.ProjectId != payment.Identity.ProjectId)
                return Results.Conflict(new { code = "payout_history_unverified" });
            var corrections = correctionRows.Where(x => x.ProjectId == version.ProjectId.ToString("D")
                && x.SubjectId == DirectFinancialCorrection.Payout + ":" + auditId.ToString("D")).Select(x => x.Action).ToArray();
            var correctionStatus = corrections.Contains(DirectFinancialCorrection.ApprovalAction) ? "approved"
                : corrections.Contains(DirectFinancialCorrection.RequestAction) ? "pending" : "none";
            items.Add(new(auditId, version.ProjectId, version.Title, payment.AmountRial.ToString(CultureInfo.InvariantCulture),
                payment.PaidAtUtc, payment.AdvanceAuditId.HasValue, payment.StageSequence, correctionStatus, canRequest && correctionStatus == "none"));
        }
        return Results.Ok(new OrganizationActivityPage<OrganizationPayoutEntry>(items, rows.Count > PageSize));
    }

    public sealed record SubmitStoppedDisposition(Guid CommandId, Guid StopAuditId, Guid ReconciliationAuditId,
        Guid InstructionAuditId, Guid? SelectionAuditId, Guid? ReservationAuditId, Guid? DestinationProjectId, Guid EvidenceId);

    public static async Task<IResult> RecordStoppedDispositionAsync(Guid organizationId, Guid projectId,
        SubmitStoppedDisposition input, ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var authority = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
                PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.payout.record", ct);
            if (!authority.Allowed) return Results.Forbid();
            if (!await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(row =>
                row.ProjectId == projectId && row.RegisteredOrganizationId == organizationId, ct))
                return Results.NotFound();
        }

        var admission = DispositionAdmission(context);
        if (admission is null)
            return Results.Json(new ResidualDispositionResult("residual_disposition_source_unavailable"), statusCode: 503);

        var clock = context.RequestServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var command = new RecordResidualDispositionCommand(input.CommandId, projectId, organizationId,
            input.StopAuditId, input.ReconciliationAuditId, input.InstructionAuditId, input.SelectionAuditId,
            input.ReservationAuditId, input.DestinationProjectId, input.EvidenceId);
        var result = await new DirectResidualDisposition(db, admission, clock).RecordAsync(caller, command, ct);
        return result.Code switch
        {
            "recorded" or "already_recorded" => Results.Ok(result),
            "payout_authority_required" => Results.Forbid(),
            "invalid_residual_disposition" => Results.BadRequest(result),
            _ => Results.Conflict(result)
        };
    }

    private static IResidualDispositionAdmission? DispositionAdmission(HttpContext context)
    {
        var sources = context.RequestServices?.GetServices<IResidualDispositionAdmission>().Take(2).ToArray();
        return sources is { Length: 1 } ? sources[0] : null;
    }

    public sealed record ReconcileStoppedProject(Guid CommandId);

    public static async Task<IResult> ReconcileStoppedAsync(Guid organizationId, Guid projectId, ReconcileStoppedProject input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        Guid stopId;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
                PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.settlement.record", ct);
            if (!auth.Allowed) return Results.Forbid();
            if (!await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(row =>
                row.ProjectId == projectId && row.RegisteredOrganizationId == organizationId, ct))
                return Results.NotFound();
            if (input.CommandId == Guid.Empty)
                return Results.BadRequest(new { code = "invalid_residual_command" });

            var key = projectId.ToString("D");
            var stops = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key && row.SubjectId == key
                && row.SubjectType == "project" && row.Action == Stopped).Select(row => row.Id).Take(2).ToListAsync(ct);
            if (stops.Count != 1) return Results.Conflict(new { code = "residual_financial_history_unverified" });
            stopId = stops[0];
        }
        var admission = ResidualAdmission(context);
        if (admission is null)
            return Results.Json(new { code = "residual_evidence_source_unavailable" }, statusCode: 503);

        var result = await new DirectStoppedResidual(db, admission).RecordAsync(caller,
            new(projectId, organizationId, stopId, input.CommandId), ct);
        return result.Code switch
        {
            "reconciled" or "already_reconciled" => Results.Ok(new { result.Code, result.AuditId }),
            "residual_organization_authority_required" => Results.Forbid(),
            _ => Results.Conflict(new { result.Code })
        };
    }

    private static IStoppedResidualAdmission? ResidualAdmission(HttpContext context)
    {
        var providers = context.RequestServices?.GetServices<IStoppedResidualAdmission>().Take(2).ToArray();
        return providers is { Length: 1 } ? providers[0] : null;
    }

    public static async Task<IResult> ListStoppedAsync(Guid organizationId, int? page, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!TryPage(page, out var offset)) return Results.BadRequest(new { code = "invalid_page" });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var auth = await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, "finance.settlement.record", ct);
        if (!auth.Allowed) return Results.Forbid();

        var matches = await (
            from assignment in db.ProjectReceivingOrganizations.AsNoTracking()
            join project in db.Projects.AsNoTracking() on assignment.ProjectId equals project.Id
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Number = project.CurrentVersionNumber }
                equals new { version.ProjectId, Number = version.VersionNumber }
            from stop in db.AuditEvents.AsNoTracking()
                .Where(x => x.ProjectId == project.Id.ToString() && x.SubjectId == x.ProjectId
                    && x.SubjectType == "project" && x.Action == Stopped)
                .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).Take(1)
            where assignment.RegisteredOrganizationId == organizationId
            orderby project.Id
            select new { project.Id, version.Title, StopId = stop.Id, stop.OccurredAtUtc })
            .Skip(offset).Take(PageSize + 1).ToListAsync(ct);

        var reconciliationEnabled = ResidualAdmission(context) is not null;
        var dispositionEnabled = DispositionAdmission(context) is not null && (await new ScopedCapabilityService(db)
            .AuthorizeAsync(caller, PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId,
                "finance.payout.record", ct)).Allowed;
        var items = new List<OrganizationStoppedEntry>();
        foreach (var project in matches.Take(PageSize))
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM moon.projects WHERE \"Id\"={project.Id} FOR UPDATE", ct);
            var residual = await DirectStoppedResidual.ReadCurrentAsync(db, project.Id, organizationId, project.StopId, ct);
            var reconciled = residual.Record;
            if (residual.Code != "already_reconciled" || reconciled is null || residual.AuditId is not Guid reconciliationId)
            {
                items.Add(new(project.Id, project.Title, project.OccurredAtUtc,
                    residual.Code == "residual_not_recorded" ? "not_recorded" : "requires_review", null, null, null,
                    CanReconcile: reconciliationEnabled && residual.Code == "residual_not_recorded"));
                continue;
            }

            var projectKey = project.Id.ToString("D");
            var organizationKey = organizationId.ToString("D");
            var dispositions = await db.AuditEvents.AsNoTracking().Where(x => x.ProjectId == projectKey
                && (x.Action == DirectResidualDisposition.ReturnAction || x.Action == DirectResidualDisposition.TransferAction))
                .Select(x => new { x.Action, x.OrganizationId, x.AfterJson }).ToListAsync(ct);

            var returns = 0;
            var transfers = 0;
            var contributors = new HashSet<string>(StringComparer.Ordinal);
            var valid = true;
            foreach (var row in dispositions)
            {
                RecordedResidualDisposition? outcome;
                try { outcome = JsonSerializer.Deserialize<RecordedResidualDisposition>(row.AfterJson ?? "null"); }
                catch (JsonException) { outcome = null; }

                if (outcome?.Command is not { } command || outcome.Share is not { } share
                    || !reconciled.Shares.Contains(share) || share.WholeRial is not > 0 || share.WholeRial != outcome.AmountRial
                    || row.OrganizationId != organizationKey || command.OrganizationId != organizationId
                    || command.SourceProjectId != project.Id || command.StopAuditId != project.StopId
                    || command.ReconciliationAuditId != reconciliationId
                    || command.DestinationProjectId.HasValue != (row.Action == DirectResidualDisposition.TransferAction)
                    || outcome.DestinationReceiptId.HasValue != command.DestinationProjectId.HasValue
                    || !contributors.Add(share.ContributorRef))
                {
                    valid = false;
                    break;
                }
                if (row.Action == DirectResidualDisposition.ReturnAction) returns++;
                else transfers++;
            }
            var options = valid && dispositionEnabled
                ? await ReadDispositionOptionsAsync(db, reconciled, reconciliationId, contributors, ct) : null;
            items.Add(valid
                ? new(project.Id, project.Title, project.OccurredAtUtc, "reconciled", reconciled.Shares.Count, returns, transfers,
                    DispositionOptions: options)
                : new(project.Id, project.Title, project.OccurredAtUtc, "requires_review", null, null, null));
        }
        return Results.Ok(new OrganizationActivityPage<OrganizationStoppedEntry>(items, matches.Count > PageSize));
    }

    private sealed record ChosenDisposition(ResidualChoiceCommand Command, RecordedResidualShare Share);
    private sealed record DelegatedDisposition(DelegatedResidualSelectionCommand Command, RecordedResidualShare Share);

    private static async Task<IReadOnlyList<OrganizationDispositionOption>> ReadDispositionOptionsAsync(
        MoonDbContext db, RecordedResidualReconciliation residual, Guid reconciliationId,
        HashSet<string> completed, CancellationToken ct)
    {
        var project = residual.ProjectId.ToString("D");
        var organization = residual.OrganizationId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == project && row.OrganizationId == organization
            && (row.Action == DirectResidualChoices.Action || row.Action == DirectResidualChoices.SelectionAction))
            .OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.Id).ToListAsync(ct);
        var options = new List<OrganizationDispositionOption>();
        foreach (var row in rows.Where(row => row.Action == DirectResidualChoices.Action))
        {
            var choice = ParseDisposition<ChosenDisposition>(row.AfterJson);
            if (choice?.Command is not { } command || choice.Share is not { WholeRial: > 0 } share
                || command.StopAuditId != residual.StopAuditId || command.ReconciliationAuditId != reconciliationId
                || command.ProjectId != residual.ProjectId || command.OrganizationId != residual.OrganizationId
                || row.SubjectId != share.ContributorRef || row.SubjectType != "residual_choice"
                || completed.Contains(share.ContributorRef) || !residual.Shares.Contains(share)) continue;

            Guid? destination = command.DestinationProjectId;
            Guid? selectionId = null;
            Guid? holdId = null;
            if (command.Kind == ResidualInstructionKinds.DelegateAineh)
            {
                var selectionRows = rows.Where(item => item.Action == DirectResidualChoices.SelectionAction
                    && item.SubjectId == row.Id.ToString("D")).Take(2).ToArray();
                if (selectionRows.Length != 1) continue;
                var selection = ParseDisposition<DelegatedDisposition>(selectionRows[0].AfterJson);
                if (selection?.Command is not { } selected || selection.Share != share
                    || selected.DelegationAuditId != row.Id || selected.ReconciliationAuditId != reconciliationId) continue;
                selectionId = selectionRows[0].Id;
                destination = selected.DestinationProjectId;
            }
            else if (command.Kind is not (ResidualInstructionKinds.Return or ResidualInstructionKinds.Transfer)) continue;

            if (command.Kind != ResidualInstructionKinds.Return)
            {
                var hold = await DirectResidualCapacity.FindByInstructionAsync(db, selectionId ?? row.Id, ct);
                if (!hold.Valid || !hold.AuditId.HasValue || !destination.HasValue) continue;
                holdId = hold.AuditId;
            }

            options.Add(new(residual.StopAuditId, reconciliationId, row.Id, selectionId, holdId,
                destination, share.WholeRial.Value.ToString(CultureInfo.InvariantCulture)));
        }
        return options;
    }

    private static T? ParseDisposition<T>(string? json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json ?? "null"); }
        catch (JsonException) { return null; }
    }

    private static RecordedExecutionPayment? ParsePayment(string? json)
    {
        try { return JsonSerializer.Deserialize<RecordedExecutionPayment>(json ?? "null"); }
        catch (JsonException) { return null; }
    }

    private static bool TryPage(int? page, out int offset)
    {
        var number = page ?? 1;
        offset = 0;
        if (number < 1 || number > int.MaxValue / PageSize) return false;
        offset = (number - 1) * PageSize;
        return true;
    }
}
