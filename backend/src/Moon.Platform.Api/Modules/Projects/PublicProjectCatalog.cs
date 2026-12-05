using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Projects;

// Explicit public projection. Never serialize the proposal document, actor IDs,
// private evaluation, or individual commitments.
public sealed record PublicProjectCard(
    Guid ProjectId, string Title, string Description, string Startup, string? ReceivingOrganization,
    string? ImpactArea, string? Region, string? TargetGroup,
    DateTimeOffset PublishedAtUtc, bool IsClosed, string? FundingCurrency,
    string? TargetMinor, string? RaisedMinor, decimal? FundingPercent, bool HasCoverImage = false,
    IReadOnlyList<PublicProjectMetric>? Metrics = null);

public sealed record PublicProjectMetric(string Label, string Value);

public static class PublicProjectCatalog
{
    public static async Task<IReadOnlyList<PublicProjectCard>> ListAsync(
        MoonDbContext db, Guid? projectId, CancellationToken ct = default)
    {
        var rows = await (
            from project in db.Projects.AsNoTracking()
            join version in db.ProjectVersions.AsNoTracking()
                on new { ProjectId = project.Id, Version = project.CurrentVersionNumber }
                equals new { version.ProjectId, Version = version.VersionNumber }
            join organization in db.Organizations.AsNoTracking() on project.OrganizationId equals organization.Id
            join associationRow in db.ProjectReceivingOrganizations.AsNoTracking()
                on project.Id equals associationRow.ProjectId into associationRows
            from association in associationRows.DefaultIfEmpty()
            join receivingOrganizationRow in db.Organizations.AsNoTracking()
                on (association == null ? (Guid?)null : association.RegisteredOrganizationId)
                equals (Guid?)receivingOrganizationRow.Id into receivingOrganizationRows
            from receivingOrganization in receivingOrganizationRows.DefaultIfEmpty()
            where project.Status == ProjectStatuses.Published && project.PublishedAtUtc.HasValue
                && project.ApprovedAtUtc.HasValue && version.IsLocked && version.LockedAtUtc.HasValue
                && organization.Type == "startup" && organization.Status == "active"
                && (!projectId.HasValue || project.Id == projectId.Value)
            orderby project.PublishedAtUtc descending, project.Id
            select new { project.Id, project.PublishedAtUtc, version.Title, version.Description,
                version.ProposalDataJson, version.FundingTargetMinor, version.FundingTargetCurrency,
                version.CoverImageDigest,
                Startup = organization.Name,
                ReceivingOrganization = receivingOrganization == null ? null : receivingOrganization.Name,
                IsModern = db.AuditEvents.Any(a => a.SubjectType=="project" && a.SubjectId==project.Id.ToString()
                    && a.Action==ApprovedProjectPublication.CompletedAction),
                IsClosed = db.Set<ExecutionCloseout>().Any(x => x.ProjectId == project.Id)
                    || db.AuditEvents.Any(a => a.SubjectType=="project" && a.SubjectId==project.Id.ToString()
                        && (a.Action=="execution.project.stopped" || a.Action=="execution.operational_closed")) }
        ).ToListAsync(ct);

        var ids = rows.Select(x => x.Id).ToArray();
        var funding = await db.FundingCommitments.AsNoTracking()
            .Where(x => ids.Contains(x.ProjectId) && x.Status == CommitmentStatuses.Reconciled)
            .GroupBy(x => new { x.ProjectId, x.Currency })
            .Select(g => new { g.Key.ProjectId, g.Key.Currency, Amount = g.Sum(x => (decimal)x.AmountMinor) })
            .ToListAsync(ct);
        var amounts = funding.ToDictionary(x => (x.ProjectId, x.Currency), x => x.Amount);
        return rows.Select(x =>
        {
            var currency = x.FundingTargetCurrency;
            var target = x.FundingTargetMinor;
            var validTarget = target.HasValue && target.Value > 0 && !string.IsNullOrWhiteSpace(currency);
            // Modern direct-payment reconciliation is not implemented yet. Do not
            // project legacy totals or a fabricated zero as its funding evidence.
            decimal? raised = validTarget && !x.IsModern ? amounts.GetValueOrDefault((x.Id, currency!)) : null;
            decimal? percent = validTarget && raised.HasValue ? raised / target!.Value * 100m : null;
            return new PublicProjectCard(x.Id, x.Title, x.Description, x.Startup, x.ReceivingOrganization,
                ReadPublishedField(x.ProposalDataJson, "حوزه اثر اجتماعی"),
                ReadPublishedField(x.ProposalDataJson, "موقعیت / منطقه اجرا"),
                ReadPublishedField(x.ProposalDataJson, "جامعه هدف"),
                x.PublishedAtUtc!.Value, x.IsClosed, validTarget ? currency : null,
                validTarget ? target!.Value.ToString(CultureInfo.InvariantCulture) : null,
                raised?.ToString(CultureInfo.InvariantCulture), percent, x.CoverImageDigest != null,
                ReadPublishedMetrics(x.ProposalDataJson));
        }).ToArray();
    }

    private static IReadOnlyList<PublicProjectMetric> ReadPublishedMetrics(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Object
                || !steps.TryGetProperty("3", out var finance) || finance.ValueKind != JsonValueKind.Object
                || !finance.TryGetProperty("عنوان شاخص", out var labels) || labels.ValueKind != JsonValueKind.Array)
                return [];

            static string? Cell(JsonElement source, string key, int index)
            {
                if (!source.TryGetProperty(key, out var values) || values.ValueKind != JsonValueKind.Array
                    || values.GetArrayLength() <= index || values[index].ValueKind != JsonValueKind.String)
                    return null;
                var value = values[index].GetString()?.Trim();
                return string.IsNullOrWhiteSpace(value) || value.Length > 120 || value.Contains('\n') || value.Contains('\r')
                    ? null : value;
            }

            var metrics = new List<PublicProjectMetric>(4);
            for (var index = 0; index < labels.GetArrayLength() && metrics.Count < 4; index++)
            {
                var label = Cell(finance, "عنوان شاخص", index);
                var target = Cell(finance, "مقدار هدف", index);
                var unit = Cell(finance, "واحد سنجش", index);
                if (label is null || target is null) continue;
                metrics.Add(new PublicProjectMetric(label, unit is null ? target : $"{target} {unit}"));
            }
            return metrics;
        }
        catch (JsonException) { return []; }
    }

    private static string? ReadPublishedField(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Object
                || !steps.TryGetProperty("1", out var first) || first.ValueKind != JsonValueKind.Object
                || !first.TryGetProperty(key, out var values) || values.ValueKind != JsonValueKind.Array
                || values.GetArrayLength() != 1 || values[0].ValueKind != JsonValueKind.String) return null;
            var value = values[0].GetString()?.Trim();
            // Reject oversized or multi-line values, rather than exposing arbitrary proposal text.
            return string.IsNullOrWhiteSpace(value) || value.Length > 200 || value.Contains('\n') || value.Contains('\r') ? null : value;
        }
        catch (JsonException) { return null; }
    }
}
