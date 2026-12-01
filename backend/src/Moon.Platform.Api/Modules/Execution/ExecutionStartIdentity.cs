using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

internal static class ExecutionStartIdentity
{
    internal static async Task<ExecutionPaymentIdentity?> ReadAsync(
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
}
