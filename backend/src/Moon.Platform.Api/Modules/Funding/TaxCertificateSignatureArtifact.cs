using System.Security.Cryptography;
using SkiaSharp;

namespace Moon.Platform.Api.Modules.Funding;

public sealed class TaxCertificateSignatureArtifact
{
    public const int MaxBytes = 512 * 1024;
    public Guid RevisionId { get; init; }
    public byte[] Data { get; init; } = [];
    public static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static byte[]? Prepare(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded) || encoded.Length > ((MaxBytes + 2) / 3) * 4) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }
        if (bytes.Length is < 8 or > MaxBytes) return null;
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.FrameCount != 1
            || codec.Info.Width is < 1 or > 1600 || codec.Info.Height is < 1 or > 800) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height,
            SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return null;
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        if (png is null || png.Size > MaxBytes) return null;
        return png.ToArray();
    }
}
