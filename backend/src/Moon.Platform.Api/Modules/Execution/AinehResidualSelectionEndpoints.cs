using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record AinehResidualDelegation(Guid DelegationAuditId, string AmountRial);
public sealed record SubmitAinehResidualSelection(Guid CommandId, Guid DelegationAuditId, Guid DestinationProjectId);

public static class AinehResidualSelectionEndpoints
{
    private sealed record Delegation(ResidualChoiceCommand Command, RecordedResidualShare Share);

    public static async Task<IResult> ListAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await new ScopedCapabilityService(db).AuthorizeAinehPrincipalAsync(caller, ct)) return Results.Forbid();
        var source = Admission(context);
        if (source is null) return Results.Ok(Array.Empty<AinehResidualDelegation>());
        var baseline = await ReadBaselineAsync(db, projectId, ct);
        if (baseline is not { AuditId: Guid reconciliationId, Record: { } residual })
            return Results.Ok(Array.Empty<AinehResidualDelegation>());

        var project = projectId.ToString("D");
        var organization = residual.OrganizationId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == project
            && row.OrganizationId == organization && row.Action == DirectResidualChoices.Action
            && row.SubjectType == "residual_choice")
            .OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.Id).ToListAsync(ct);
        var selections = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == project
            && row.OrganizationId == organization && row.Action == DirectResidualChoices.SelectionAction
            && row.SubjectType == "residual_delegation").Select(row => row.SubjectId).ToListAsync(ct);
        var selected = selections.ToHashSet(StringComparer.Ordinal);
        var result = new List<AinehResidualDelegation>();
        foreach (var row in rows)
        {
            if (selected.Contains(row.Id.ToString("D"))) continue;
            Delegation? value;
            try { value = JsonSerializer.Deserialize<Delegation>(row.AfterJson ?? "null"); }
            catch (JsonException) { continue; }
            if (value?.Command is not { } command || value.Share is not { WholeRial: > 0 } share
                || command.Kind != ResidualInstructionKinds.DelegateAineh || command.DestinationProjectId.HasValue
                || command.ProjectId != projectId || command.OrganizationId != residual.OrganizationId
                || command.StopAuditId != residual.StopAuditId || command.ReconciliationAuditId != reconciliationId
                || row.CorrelationId != command.CommandId.ToString("D") || row.SubjectId != share.ContributorRef
                || !residual.Shares.Contains(share)) continue;
            result.Add(new(row.Id, share.WholeRial.Value.ToString(CultureInfo.InvariantCulture)));
        }
        return Results.Ok(result);
    }

    public static async Task<IResult> SelectAsync(Guid projectId, SubmitAinehResidualSelection input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (input.CommandId == Guid.Empty || input.DelegationAuditId == Guid.Empty
            || input.DestinationProjectId == Guid.Empty || input.DestinationProjectId == projectId)
            return Results.BadRequest(new { code = "invalid_delegated_selection" });

        ResidualReconciliationResult? baseline;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (!await new ScopedCapabilityService(db).AuthorizeAinehPrincipalAsync(caller, ct)) return Results.Forbid();
            baseline = await ReadBaselineAsync(db, projectId, ct);
        }
        if (baseline is not { AuditId: Guid reconciliationId, Record: { } residual })
            return Results.Conflict(new { code = "residual_reconciliation_changed" });
        var source = Admission(context);
        if (source is null)
            return Results.Json(new { code = "residual_choice_source_unavailable" }, statusCode: 503);

        var clock = context.RequestServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var command = new DelegatedResidualSelectionCommand(input.CommandId, projectId, residual.OrganizationId,
            residual.StopAuditId, reconciliationId, input.DelegationAuditId, input.DestinationProjectId);
        var result = await new DirectResidualChoices(db, source, clock).SelectDelegatedDestinationAsync(caller, command, ct);
        return result.Code switch
        {
            "recorded" or "already_recorded" => Results.Ok(result),
            "aineh_principal_required" => Results.Forbid(),
            _ => Results.Conflict(result)
        };
    }

    private static IResidualChoiceAdmission? Admission(HttpContext context)
    {
        var sources = context.RequestServices?.GetServices<IResidualChoiceAdmission>().Take(2).ToArray();
        return sources is { Length: 1 } ? sources[0] : null;
    }

    private static async Task<ResidualReconciliationResult?> ReadBaselineAsync(MoonDbContext db, Guid projectId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var organizationId = await db.ProjectReceivingOrganizations.AsNoTracking().Where(row => row.ProjectId == projectId)
            .Select(row => (Guid?)row.RegisteredOrganizationId).SingleOrDefaultAsync(ct);
        var key = projectId.ToString("D");
        var stops = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key && row.SubjectId == key
            && row.SubjectType == "project" && row.Action == "execution.project.stopped").Select(row => row.Id).Take(2).ToListAsync(ct);
        if (organizationId is not Guid organization || stops.Count != 1) return null;
        var residual = await DirectStoppedResidual.ReadCurrentAsync(db, projectId, organization, stops[0], ct);
        return residual.Code == "already_reconciled" ? residual : null;
    }
}
