using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Modules.Projects;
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
            if (command.Kind == ApprovedReportingBoundary.Submitted && command.Identity.StageSequence is int sequence)
            {
                var version = await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v =>
                    v.ProjectId == command.Identity.ProjectId && v.Id == command.Identity.ApprovedVersionId, ct);
                if (version is null || !version.IsLocked || version.LockedAtUtc is null) return null;
                var plan = CompleteProjectPlan.BuildReview(version);
                if (!plan.StructurallyComplete || plan.PlanDigest != command.Identity.PlanDigest) return null;
                var stage = plan.Stages?.SingleOrDefault(x => x.Number == sequence);
                if (stage is null) return null;
                if (plan.StageEvidenceRequirementsComplete)
                {
                    var manifest = StageEvidenceManifest.Create(command, stage, subject);
                    if (manifest is null) return null;
                    foreach (var digest in manifest.AttachmentDigests)
                        await store.ReadVerifiedAsync(new(command.Identity, command.ReportId, ReportArtifactKind.StageEvidence, digest), ct);
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
                    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    await store.PutAsync(new(command.Identity, command.ReportId, ReportArtifactKind.StageEvidenceManifest, hash), bytes, ct);
                    return new(subject, StageEvidenceManifest.ReferencePrefix + hash, null, null, null);
                }
                if (command.StageEvidence is not null) return null;
            }
            return new(subject, "sha256:" + command.ReportDigest, null, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
