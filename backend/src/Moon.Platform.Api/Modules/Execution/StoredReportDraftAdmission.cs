using System.Security.Claims;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

// This adapter attests stored private bytes, not completeness, factual truth,
// performance, public privacy review or final approval. Development registration only.
public sealed class StoredReportDraftAdmission(IReportArtifactStore store) : IRecordedReportAdmission
{
    public bool Supports(string kind) => kind is ApprovedReportingBoundary.Submitted or ApprovedReportingBoundary.Rejected;

    public async Task<VerifiedReportProof?> VerifyAsync(ClaimsPrincipal caller, RecordReportCommand command,
        MoonDbContext db, CancellationToken ct)
    {
        var subject = caller.FindFirstValue("sub");
        if (!Supports(command.Kind) || db.Database.CurrentTransaction is null
            || caller.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject))
            return null;
        try
        {
            await store.ReadVerifiedAsync(new(command.Identity, command.ReportId,
                ReportArtifactKind.PrivateReport, command.ReportDigest), ct);
            return new(subject, "sha256:" + command.ReportDigest, null, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
