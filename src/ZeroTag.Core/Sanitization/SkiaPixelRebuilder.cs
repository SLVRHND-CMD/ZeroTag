using SkiaSharp;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Rebuilds image files from raw RGBA pixel buffers via SkiaSharp (Nuclear Rebuild),
/// baking EXIF orientation into pixel coordinates and stripping all metadata, ICC profiles,
/// unknown chunks, and trailing bytes.
/// </summary>
public sealed class SkiaPixelRebuilder
{
    public sealed record RebuildOutcome(string OutputPath, bool FormatConvertedToPng);

    public Task<RebuildOutcome> RebuildAsync(
        string sourcePath,
        string requestedOutputPath,
        int jpegQuality = 92,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedOutputPath);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var inputStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var codec = SKCodec.Create(inputStream)
                ?? throw new InvalidDataException($"SkiaSharp cannot decode image '{Path.GetFileName(sourcePath)}'.");

            var sourceInfo = codec.Info;
            var decodeInfo = new SKImageInfo(
                sourceInfo.Width,
                sourceInfo.Height,
                SKColorType.Rgba8888,
                SKAlphaType.Premul,
                SKColorSpace.CreateSrgb());

            using var decodedBitmap = SKBitmap.Decode(codec, decodeInfo)
                ?? throw new InvalidDataException($"Failed to decode pixel buffer from '{Path.GetFileName(sourcePath)}'.");

            using var orientedBitmap = ApplyOriginTransform(decodedBitmap, codec.EncodedOrigin);
            cancellationToken.ThrowIfCancellationRequested();

            var (format, actualOutputPath, converted) = ResolveFormatAndPath(sourcePath, requestedOutputPath);
            var quality = format == SKEncodedImageFormat.Png
                ? 100
                : Math.Clamp(jpegQuality, 10, 100);

            var parentDir = Path.GetDirectoryName(actualOutputPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            using var cleanImage = SKImage.FromBitmap(orientedBitmap);
            using var encodedData = cleanImage.Encode(format, quality)
                ?? throw new InvalidOperationException($"SkiaSharp failed to re-encode image to {format}.");

            using var outStream = new FileStream(actualOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            encodedData.SaveTo(outStream);
            outStream.Flush();

            return new RebuildOutcome(actualOutputPath, converted);
        }, cancellationToken);
    }

    private static (SKEncodedImageFormat Format, string OutputPath, bool Converted) ResolveFormatAndPath(
        string sourcePath,
        string requestedOutputPath)
    {
        var ext = Path.GetExtension(requestedOutputPath).ToLowerInvariant();
        switch (ext)
        {
            case ".png":
                return (SKEncodedImageFormat.Png, requestedOutputPath, false);
            case ".jpg":
            case ".jpeg":
                return (SKEncodedImageFormat.Jpeg, requestedOutputPath, false);
            case ".webp":
                return (SKEncodedImageFormat.Webp, requestedOutputPath, false);
            default:
                var pngPath = EnsureNonOverwritingPngPath(sourcePath, requestedOutputPath);
                return (SKEncodedImageFormat.Png, pngPath, true);
        }
    }

    private static string EnsureNonOverwritingPngPath(string sourcePath, string requestedOutputPath)
    {
        var canonicalSource = Path.GetFullPath(sourcePath);
        var dir = Path.GetDirectoryName(requestedOutputPath) ?? Path.GetTempPath();
        var stem = Path.GetFileNameWithoutExtension(requestedOutputPath);
        var candidate = Path.GetFullPath(Path.Combine(dir, $"{stem}.png"));

        var suffix = 2;
        while (string.Equals(candidate, canonicalSource, StringComparison.OrdinalIgnoreCase) || File.Exists(candidate))
        {
            candidate = Path.GetFullPath(Path.Combine(dir, $"{stem}_{suffix}.png"));
            suffix++;
        }

        return candidate;
    }

    private static SKBitmap ApplyOriginTransform(SKBitmap source, SKEncodedOrigin origin)
    {
        var w = source.Width;
        var h = source.Height;

        var swapsDimensions = origin is SKEncodedOrigin.LeftTop
            or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom
            or SKEncodedOrigin.LeftBottom;

        var targetWidth = swapsDimensions ? h : w;
        var targetHeight = swapsDimensions ? w : h;

        var target = new SKBitmap(new SKImageInfo(
            targetWidth,
            targetHeight,
            SKColorType.Rgba8888,
            SKAlphaType.Premul,
            SKColorSpace.CreateSrgb()));

        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);

        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(270);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(h, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(h, w);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, w);
                canvas.RotateDegrees(270);
                break;
        }

        canvas.DrawBitmap(source, 0, 0);
        canvas.Flush();
        return target;
    }
}
