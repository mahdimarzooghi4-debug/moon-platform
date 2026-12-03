using System.Security.Cryptography;
using Moon.Platform.Api.Modules.AdminManagement;

namespace Moon.Platform.Api.Modules.Projects;

public sealed class ProjectCoverImage
{
    public Guid VersionId { get; init; }
    public byte[] Data { get; init; } = [];
}
public sealed record ProjectCoverChange(string? ContentType = null, string? DataBase64 = null, bool Remove = false);

public static class ProjectCover
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static bool Matches(string? digest, byte[]? bytes) =>
        digest is { Length: 64 } && bytes is { Length: > 0 and <= MaxBytes } &&
        string.Equals(digest, Digest(bytes), StringComparison.Ordinal);

    public static async Task<(bool Valid, byte[]? Data)> PrepareAsync(ProjectCoverChange change, CancellationToken ct)
    {
        if (change.Remove) return (change.ContentType is null && change.DataBase64 is null, null);
        if (change.ContentType is not ("image/jpeg" or "image/png" or "image/webp")
            || string.IsNullOrEmpty(change.DataBase64) || change.DataBase64.Length > ((MaxBytes + 2) / 3) * 4)
            return (false, null);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(change.DataBase64); }
        catch (FormatException) { return (false, null); }
        var optimized = await DisplayImageOptimizer.OptimizeAsync(bytes, change.ContentType, "cover", DisplayImageKind.ProjectCover, ct);
        return (optimized is not null, optimized?.Data);
    }
}
