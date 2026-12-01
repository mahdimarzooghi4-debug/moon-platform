using System.Security.Cryptography;

namespace Moon.Platform.Api.Modules.Execution;

public enum ReportArtifactKind { PrivateReport, PublicRepresentation, StageEvidence, StageEvidenceManifest, FinalReportEvidence, FinalReportEvidenceManifest }

public sealed record ReportArtifactKey(ReportIdentity Identity, Guid ReportId,
    ReportArtifactKind Kind, string Digest);

// Internal storage only; scoped authorization and evidence/review admission are separate.
public interface IReportArtifactStore
{
    Task PutAsync(ReportArtifactKey key, ReadOnlyMemory<byte> content, CancellationToken ct = default);
    Task<byte[]> ReadVerifiedAsync(ReportArtifactKey key, CancellationToken ct = default);
}

// Local integration adapter; dedicated private root must be exclusively controlled
// by the service account, without external writers or symlinks. Not a public file server.
public sealed class LocalReportArtifactStore : IReportArtifactStore
{
    private readonly string root;

    public LocalReportArtifactStore(string privateRoot)
    {
        if (string.IsNullOrWhiteSpace(privateRoot) || !Path.IsPathFullyQualified(privateRoot))
            throw new ArgumentException("An absolute private storage directory is required.", nameof(privateRoot));
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(privateRoot));
        if (root == Path.GetPathRoot(root))
            throw new ArgumentException("A dedicated storage directory is required.", nameof(privateRoot));
    }

    public async Task PutAsync(ReportArtifactKey key, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var path = ArtifactPath(key);
        var bytes = content.ToArray();
        Verify(key, bytes);
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            await ReadVerifiedAsync(key, ct);
            return;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, ct);
                await stream.FlushAsync(ct);
                stream.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            try { File.Move(temporary, path, overwrite: false); }
            catch (IOException) when (File.Exists(path))
            {
                await ReadVerifiedAsync(key, ct);
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<byte[]> ReadVerifiedAsync(ReportArtifactKey key, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(ArtifactPath(key), ct);
        Verify(key, bytes);
        return bytes;
    }

    private string ArtifactPath(ReportArtifactKey key)
    {
        if (!ApprovedReportingBoundary.ValidIdentity(key.Identity) || key.ReportId == Guid.Empty
            || !ApprovedReportingBoundary.ValidDigest(key.Digest))
            throw new ArgumentException("Invalid report artifact identity.", nameof(key));
        var kind = key.Kind switch
        {
            ReportArtifactKind.PrivateReport => "private",
            ReportArtifactKind.PublicRepresentation => "public-representation",
            ReportArtifactKind.StageEvidence => "stage-evidence",
            ReportArtifactKind.StageEvidenceManifest => "stage-evidence-manifest",
            ReportArtifactKind.FinalReportEvidence => "final-report-evidence",
            ReportArtifactKind.FinalReportEvidenceManifest => "final-report-evidence-manifest",
            _ => throw new ArgumentException("Invalid report artifact kind.", nameof(key))
        };
        return Path.Combine(root, key.Identity.ProjectId.ToString("N"), key.Identity.ApprovedVersionId.ToString("N"),
            key.Identity.PlanDigest, key.Identity.StageSequence?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "final",
            key.ReportId.ToString("N"), kind, key.Digest);
    }

    private static void Verify(ReportArtifactKey key, byte[] bytes)
    {
        if (bytes.Length == 0 || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), key.Digest, StringComparison.Ordinal))
            throw new InvalidDataException("Report artifact bytes do not match the expected digest.");
    }
}
