using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record PublishedStoppageNotice(string Text, DateTimeOffset PublishedAtUtc);

public sealed class StoppagePublication(MoonDbContext db, IReportArtifactStore store)
{
    public const string RequestedAction = "execution.stoppage.publication_requested";
    public const string CompletedAction = "execution.stoppage.published";
    private const string Actor = "system:moon-stoppage-publication";
    private const string StopAction = "execution.project.stopped";
    private sealed record Publication(Guid StopAuditId, Guid ApprovedStopReportRef, string ApprovedPublicReportDigest);
    private sealed record VerifiedNotice(AuditEvent Request, Publication Approval, string Text);

    public async Task<ReportPublicationResult> PublishAsync(Guid requestId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == requestId && row.Action == RequestedAction, ct);
        if (request is null || !Guid.TryParseExact(request.ProjectId, "D", out var projectId))
            return new("stoppage_publication_request_missing");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var notice = await ReadApprovedAsync(projectId, ct);
        if (notice is null || notice.Request.Id != requestId) return new("stoppage_publication_unverified");

        var completions = await CompletionsAsync(projectId, ct);
        if (completions.Count != 0 && (completions.Count != 1 || !Matches(completions[0], notice)))
            return new("stoppage_publication_unverified");

        if (completions.Count == 0)
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(Actor, CompletedAction, "project",
                request.SubjectId, request.CorrelationId, request.OrganizationId, request.ProjectId,
                AfterJson: JsonSerializer.Serialize(notice.Approval)), ct);

        var receivingOrganization = await db.ProjectReceivingOrganizations.AsNoTracking()
            .Where(row => row.ProjectId == projectId).Select(row => (Guid?)row.RegisteredOrganizationId).SingleOrDefaultAsync(ct);
        if (receivingOrganization is Guid organizationId)
        {
            var residual = await DirectStoppedResidual.ReadCurrentAsync(db, projectId, organizationId, notice.Approval.StopAuditId, ct);
            if (residual.Code == "already_reconciled" && residual.AuditId is Guid reconciliationId && residual.Record is { } record)
                await DirectStoppedResidual.EnqueuePublishedChoiceSmsAsync(db, record, reconciliationId, ct);
        }
        await tx.CommitAsync(ct);
        return new(completions.Count == 0 ? "published" : "already_published");
    }

    internal static async Task<bool> HasRecordedPublicationAsync(MoonDbContext db, Guid projectId, Guid stopId, CancellationToken ct)
    {
        var key = projectId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key
            && (row.Action == RequestedAction || row.Action == CompletedAction)).Take(3).ToListAsync(ct);
        if (rows.Count != 2) return false;
        var requests = rows.Where(row => row.Action == RequestedAction).ToArray();
        var completions = rows.Where(row => row.Action == CompletedAction).ToArray();
        if (requests.Length != 1 || completions.Length != 1
            || ReadApproval(requests[0].AfterJson) is not { } approval || approval.StopAuditId != stopId)
            return false;
        return Matches(completions[0], new(requests[0], approval, ""));
    }

    public async Task<PublishedStoppageNotice?> ReadPublicAsync(Guid projectId, CancellationToken ct = default)
    {
        var completions = await CompletionsAsync(projectId, ct);
        if (completions.Count != 1) return null;
        var notice = await ReadApprovedAsync(projectId, ct);
        return notice is not null && Matches(completions[0], notice)
            ? new(notice.Text, completions[0].OccurredAtUtc) : null;
    }

    private async Task<VerifiedNotice?> ReadApprovedAsync(Guid projectId, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(row => row.Id == projectId, ct);
        if (project?.PublishedAtUtc is null) return null;
        var key = projectId.ToString("D");
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key
            && (row.Action == StopAction || row.Action == RequestedAction)).Take(3).ToListAsync(ct);
        if (rows.Count != 2 || rows.Count(row => row.Action == StopAction) != 1) return null;
        var stop = rows.Single(row => row.Action == StopAction);
        var request = rows.Single(row => row.Action == RequestedAction);
        if (stop.SubjectType != "project" || stop.SubjectId != key || request.SubjectType != "project"
            || request.SubjectId != key || request.OrganizationId != stop.OrganizationId
            || stop.OrganizationId != project.OrganizationId.ToString("D")
            || string.IsNullOrWhiteSpace(stop.ActorSubject) || request.ActorSubject != stop.ActorSubject
            || request.CorrelationId != stop.CorrelationId || !Guid.TryParse(stop.CorrelationId, out var commandId)
            || commandId == Guid.Empty || request.OccurredAtUtc < stop.OccurredAtUtc) return null;

        try
        {
            var approval = JsonSerializer.Deserialize<Publication>(request.AfterJson ?? "null");
            if (approval is null || approval.StopAuditId != stop.Id || approval.ApprovedStopReportRef == Guid.Empty
                || !ApprovedReportingBoundary.ValidDigest(approval.ApprovedPublicReportDigest)) return null;
            using var document = JsonDocument.Parse(stop.AfterJson ?? "null");
            var decision = document.RootElement;
            if (decision.GetProperty("ApprovedStopReportRef").GetGuid() != approval.ApprovedStopReportRef
                || decision.GetProperty("ApprovedPublicReportDigest").GetString() != approval.ApprovedPublicReportDigest)
                return null;
            var identity = new ReportIdentity(projectId, decision.GetProperty("VersionId").GetGuid(),
                decision.GetProperty("PlanDigest").GetString() ?? "", null);
            if (!ApprovedReportingBoundary.ValidIdentity(identity)) return null;
            var bytes = await store.ReadVerifiedAsync(new(identity, approval.ApprovedStopReportRef,
                ReportArtifactKind.PublicRepresentation, approval.ApprovedPublicReportDigest), ct);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != approval.ApprovedPublicReportDigest) return null;
            var text = new UTF8Encoding(false, true).GetString(bytes);
            return string.IsNullOrWhiteSpace(text) ? null : new(request, approval, text);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }

    private Task<List<AuditEvent>> CompletionsAsync(Guid projectId, CancellationToken ct)
    {
        var key = projectId.ToString("D");
        return db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == key && row.Action == CompletedAction)
            .Take(2).ToListAsync(ct);
    }

    private static bool Matches(AuditEvent row, VerifiedNotice notice) => row.ActorSubject == Actor
        && row.SubjectType == "project" && row.SubjectId == notice.Request.SubjectId
        && row.CorrelationId == notice.Request.CorrelationId && row.OrganizationId == notice.Request.OrganizationId
        && row.OccurredAtUtc >= notice.Request.OccurredAtUtc
        && ReadApproval(row.AfterJson) == notice.Approval;

    private static Publication? ReadApproval(string? json)
    {
        try { return JsonSerializer.Deserialize<Publication>(json ?? "null"); }
        catch (JsonException) { return null; }
    }
}
