using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record SubmitResidualChoice(Guid CommandId, string Kind, Guid? DestinationProjectId);

public static class ResidualChoiceEndpoint
{
    public static async Task<IResult> ViewAsync(Guid projectId, ClaimsPrincipal caller, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (caller.Identity?.IsAuthenticated != true) return Results.Unauthorized();
        var providers = context.RequestServices?.GetServices<IResidualChoiceAdmission>().Take(2).ToArray();
        if (providers is not [RecordedResidualChoiceAdmission source])
            return Results.Json(new { code = "residual_choice_source_unavailable" }, statusCode: 503);
        var deadline = await source.RecordViewAsync(caller, projectId, ct);
        return deadline is null ? Results.NotFound() : Results.Ok(new { decisionDeadlineUtc = deadline });
    }

    public static async Task<IResult> RecordAsync(Guid projectId, SubmitResidualChoice input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (caller.Identity?.IsAuthenticated != true) return Results.Unauthorized();
        if (input.CommandId == Guid.Empty
            || input.Kind is not (ResidualInstructionKinds.Return or ResidualInstructionKinds.Transfer
                or ResidualInstructionKinds.DelegateAineh)
            || (input.Kind == ResidualInstructionKinds.Transfer
                ? !input.DestinationProjectId.HasValue || input.DestinationProjectId == Guid.Empty || input.DestinationProjectId == projectId
                : input.DestinationProjectId.HasValue))
            return Results.BadRequest(new { code = "invalid_residual_choice" });

        var providers = context.RequestServices?.GetServices<IResidualChoiceAdmission>().Take(2).ToArray();
        if (providers is not { Length: 1 })
            return Results.Json(new { code = "residual_choice_source_unavailable" }, statusCode: 503);

        ResidualChoiceCommand command;
        await using (var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct))
        {
            var organization = await db.ProjectReceivingOrganizations.AsNoTracking()
                .Where(row => row.ProjectId == projectId).Select(row => (Guid?)row.RegisteredOrganizationId).SingleOrDefaultAsync(ct);
            if (organization is not Guid organizationId) return Results.NotFound();
            var key = projectId.ToString("D");
            var stops = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key && row.SubjectId == key
                && row.SubjectType == "project" && row.Action == "execution.project.stopped")
                .Select(row => row.Id).Take(2).ToListAsync(ct);
            if (stops.Count != 1) return Results.NotFound();

            var residual = await DirectStoppedResidual.ReadCurrentAsync(db, projectId, organizationId, stops[0], ct);
            if (residual.Code != "already_reconciled" || residual.AuditId is not Guid reconciliationId)
                return Results.Conflict(new { code = "residual_reconciliation_unavailable" });
            command = new(input.CommandId, projectId, organizationId, stops[0], reconciliationId, input.Kind, input.DestinationProjectId);
        }

        var clock = context.RequestServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var result = await new DirectResidualChoices(db, providers[0], clock).RecordAsync(caller, command, ct);
        return result.Code switch
        {
            "recorded" or "already_recorded" => Results.Ok(new { result.Code }),
            "contributor_identity_required" or "contributor_share_not_found" or "residual_choice_evidence_unverified" =>
                Results.NotFound(),
            "invalid_residual_choice" => Results.BadRequest(new { result.Code }),
            _ => Results.Conflict(new { result.Code })
        };
    }
}
