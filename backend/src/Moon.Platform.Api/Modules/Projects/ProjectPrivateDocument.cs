namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProjectPrivateDocumentChange(string? DataBase64 = null, bool Remove = false);

public sealed class ProjectPrivateDocument
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public Guid VersionId { get; init; }
    public byte[] Data { get; init; } = [];

    public static (bool Valid, byte[]? Data) Prepare(ProjectPrivateDocumentChange? change)
    {
        if (change is null) return (true, null);
        if (change.Remove) return (change.DataBase64 is null, null);
        if (string.IsNullOrEmpty(change.DataBase64) || change.DataBase64.Length > ((MaxBytes + 2) / 3) * 4)
            return (false, null);

        byte[] bytes;
        try { bytes = Convert.FromBase64String(change.DataBase64); }
        catch (FormatException) { return (false, null); }
        return IsPdf(bytes) ? (true, bytes) : (false, null);
    }

    public static bool Matches(string digest, byte[]? bytes) =>
        bytes is not null && IsPdf(bytes) && string.Equals(digest, ProjectCover.Digest(bytes), StringComparison.Ordinal);

    private static bool IsPdf(byte[] bytes) =>
        bytes.Length is > 5 and <= MaxBytes && bytes.AsSpan().StartsWith("%PDF-"u8);
}
