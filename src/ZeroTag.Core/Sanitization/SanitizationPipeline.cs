using ZeroTag.Core.Inspection;
using ZeroTag.Core.Models;
using ZeroTag.Core.Output;
using ZeroTag.Core.Platform;
using ZeroTag.Core.Tools;

namespace ZeroTag.Core.Sanitization;

/// <summary>
/// Executes ZeroTag file sanitization off the UI thread while preserving original files
/// and running an automatic post-clean verification inspection on every output file.
/// </summary>
public sealed class SanitizationPipeline : ISanitizationPipeline
{
    private readonly IMetadataInspector _inspector;
    private readonly OutputPathResolver _pathResolver;
    private readonly IExternalToolLocator _toolLocator;
    private readonly IProcessRunner _processRunner;
    private readonly OpenXmlScrubber _openXmlScrubber;
    private readonly PngNativeScrubber _pngNativeScrubber;
    private readonly UnicodeWatermarkScrubber _unicodeScrubber;
    private readonly SkiaPixelRebuilder _pixelRebuilder;
    private readonly INtfsAdsService _adsService;

    public SanitizationPipeline(
        IMetadataInspector inspector,
        OutputPathResolver pathResolver,
        IExternalToolLocator toolLocator,
        IProcessRunner processRunner,
        OpenXmlScrubber openXmlScrubber,
        PngNativeScrubber pngNativeScrubber,
        UnicodeWatermarkScrubber unicodeScrubber,
        SkiaPixelRebuilder pixelRebuilder,
        INtfsAdsService adsService)
    {
        _inspector = inspector;
        _pathResolver = pathResolver;
        _toolLocator = toolLocator;
        _processRunner = processRunner;
        _openXmlScrubber = openXmlScrubber;
        _pngNativeScrubber = pngNativeScrubber;
        _unicodeScrubber = unicodeScrubber;
        _pixelRebuilder = pixelRebuilder;
        _adsService = adsService;
    }

    public async Task<FileSanitizationResult> SanitizeFileAsync(
        DiscoveredFile file,
        SanitizationOptions options,
        ISet<string>? reservedOutputPaths = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(options);

        var actions = new List<string>();
        var warnings = new List<string>();
        MetadataInspectionResult? beforeInspection = null;
        string? outputPath = null;

        try
        {
            progress?.Report(10);
            beforeInspection = await _inspector.InspectAsync(file.FullPath, cancellationToken).ConfigureAwait(false);

            progress?.Report(25);
            outputPath = _pathResolver.ResolveOutputPath(file, options, reservedOutputPaths);
            var outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            progress?.Report(45);
            outputPath = await ExecuteModeCleaningAsync(
                file,
                outputPath,
                options,
                actions,
                warnings,
                cancellationToken).ConfigureAwait(false);

            if (options.Mode != CleaningMode.LosslessScrub)
            {
                var removedAds = _adsService.RemoveNonDefaultStreams(outputPath);
                if (removedAds.Count > 0)
                {
                    actions.Add($"Stripped NTFS Alternate Data Stream(s): {string.Join(", ", removedAds)}");
                }
            }

            progress?.Report(80);
            var afterInspection = await _inspector.InspectAsync(outputPath, cancellationToken).ConfigureAwait(false);
            var diff = BuildDiff(beforeInspection, afterInspection, actions);

            progress?.Report(100);
            return new FileSanitizationResult(
                SourcePath: file.FullPath,
                OutputPath: outputPath,
                Success: true,
                IsVerifiedClean: diff.IsVerifiedClean,
                BeforeInspection: beforeInspection,
                AfterInspection: afterInspection,
                Diff: diff,
                ErrorMessage: null,
                Warnings: warnings);
        }
        catch (OperationCanceledException)
        {
            TryDeletePartialOutput(file.FullPath, outputPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDeletePartialOutput(file.FullPath, outputPath);
            return new FileSanitizationResult(
                SourcePath: file.FullPath,
                OutputPath: null,
                Success: false,
                IsVerifiedClean: false,
                BeforeInspection: beforeInspection,
                AfterInspection: null,
                Diff: null,
                ErrorMessage: ex.Message,
                Warnings: warnings);
        }
    }

    private async Task<string> ExecuteModeCleaningAsync(
        DiscoveredFile file,
        string outputPath,
        SanitizationOptions options,
        ICollection<string> actions,
        ICollection<string> warnings,
        CancellationToken cancellationToken)
    {
        switch (file.Category)
        {
            case FileCategory.Image:
                return await CleanImageAsync(file.FullPath, outputPath, options, actions, warnings, cancellationToken)
                    .ConfigureAwait(false);

            case FileCategory.Pdf:
                await CleanPdfAsync(file.FullPath, outputPath, options.Mode, actions, warnings, cancellationToken)
                    .ConfigureAwait(false);
                return outputPath;

            case FileCategory.OfficeOpenXml:
                var deepClean = options.Mode != CleaningMode.LosslessScrub;
                var openXmlActions = await _openXmlScrubber
                    .ScrubAsync(file.FullPath, outputPath, deepClean, cancellationToken)
                    .ConfigureAwait(false);
                foreach (var a in openXmlActions)
                {
                    actions.Add(a);
                }
                if (openXmlActions.Count == 0)
                {
                    actions.Add(deepClean
                        ? "Rewrote clean OpenXML package (Structural Deep Clean)"
                        : "Rewrote clean OpenXML package (Lossless Scrub)");
                }
                return outputPath;

            case FileCategory.Video:
            case FileCategory.Audio:
                await CleanMediaAsync(file.FullPath, outputPath, actions, cancellationToken).ConfigureAwait(false);
                return outputPath;

            case FileCategory.PlainText:
                var removedChars = await _unicodeScrubber
                    .ScrubFileAsync(file.FullPath, outputPath, cancellationToken)
                    .ConfigureAwait(false);
                actions.Add(removedChars > 0
                    ? $"Stripped {removedChars} invisible Unicode watermark character(s)"
                    : "Normalized clean UTF-8 text (no invisible watermarks found)");
                return outputPath;

            default:
                throw new NotSupportedException($"Unsupported file category '{file.Category}'.");
        }
    }

    private async Task<string> CleanImageAsync(
        string sourcePath,
        string outputPath,
        SanitizationOptions options,
        ICollection<string> actions,
        ICollection<string> warnings,
        CancellationToken cancellationToken)
    {
        if (options.Mode == CleaningMode.NuclearRebuild)
        {
            var outcome = await _pixelRebuilder
                .RebuildAsync(sourcePath, outputPath, options.NuclearJpegQuality, cancellationToken)
                .ConfigureAwait(false);
            actions.Add("Re-encoded raw pixel buffer via SkiaSharp (EXIF orientation baked into pixels; all chunks, ICC profiles, and trailing bytes destroyed)");
            if (outcome.FormatConvertedToPng)
            {
                warnings.Add($"Container '{Path.GetExtension(sourcePath)}' converted to clean lossless PNG during Nuclear Rebuild.");
            }
            return outcome.OutputPath;
        }

        var exifTool = _toolLocator.ResolveToolPath("exiftool");
        if (exifTool is not null)
        {
            var args = ExifToolCommandBuilder.BuildLosslessScrubArgs(sourcePath, outputPath);
            var procResult = await _processRunner
                .RunAsync(exifTool, args, TimeSpan.FromMinutes(2), cancellationToken)
                .ConfigureAwait(false);

            if (procResult.TimedOut || procResult.ExitCode != 0 || !File.Exists(outputPath))
            {
                var detail = string.IsNullOrWhiteSpace(procResult.StandardError)
                    ? $"Exit code {procResult.ExitCode}"
                    : procResult.StandardError.Trim();
                throw new InvalidOperationException($"ExifTool failed while scrubbing image: {detail}");
            }

            actions.Add("Losslessly stripped EXIF/XMP/IPTC/C2PA/JUMBF tags via ExifTool while preserving ICC_Profile and Orientation");
            return outputPath;
        }

        if (Path.GetExtension(sourcePath).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            var pngActions = await _pngNativeScrubber
                .ScrubLosslessAsync(sourcePath, outputPath, cancellationToken)
                .ConfigureAwait(false);
            foreach (var action in pngActions)
            {
                actions.Add(action);
            }
            warnings.Add("exiftool not found in tools/; used ZeroTag native PNG lossless scrubber (ICC profiles preserved).");
            return outputPath;
        }

        throw new InvalidOperationException(
            $"exiftool is required for Lossless Scrub on {Path.GetExtension(sourcePath)} files. Place exiftool.exe in tools/ or select Nuclear Rebuild.");
    }

    private async Task CleanPdfAsync(
        string sourcePath,
        string outputPath,
        CleaningMode mode,
        ICollection<string> actions,
        ICollection<string> warnings,
        CancellationToken cancellationToken)
    {
        var exifTool = _toolLocator.ResolveToolPath("exiftool");
        var qpdf = _toolLocator.ResolveToolPath("qpdf");

        if (mode == CleaningMode.LosslessScrub)
        {
            if (exifTool is null)
            {
                throw new InvalidOperationException("exiftool is not available in tools/. Place exiftool.exe in tools/ to strip PDF metadata.");
            }

            var args = ExifToolCommandBuilder.BuildPdfMetadataStripArgs(sourcePath, outputPath);
            var res = await _processRunner.RunAsync(exifTool, args, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (res.TimedOut || res.ExitCode != 0 || !File.Exists(outputPath))
            {
                throw new InvalidOperationException($"ExifTool failed while scrubbing PDF: {res.StandardError.Trim()}");
            }

            actions.Add("Stripped PDF document metadata via ExifTool");
            return;
        }

        // StructuralDeepClean or NuclearRebuild -> flatten incremental saves with QPDF
        if (qpdf is null)
        {
            throw new InvalidOperationException("qpdf is not available in tools/. Place qpdf.exe in tools/ to flatten PDF incremental save history.");
        }

        if (exifTool is null)
        {
            var qpdfArgs = QpdfCommandBuilder.BuildDeepCleanArgs(sourcePath, outputPath);
            var qpdfRes = await _processRunner.RunAsync(qpdf, qpdfArgs, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (qpdfRes.TimedOut || (qpdfRes.ExitCode != 0 && qpdfRes.ExitCode != 3) || !File.Exists(outputPath))
            {
                throw new InvalidOperationException($"QPDF failed while flattening PDF: {qpdfRes.StandardError.Trim()}");
            }

            actions.Add("Flattened PDF incremental save history & deleted revisions via QPDF");
            warnings.Add("exiftool not found in tools/; QPDF flattened revisions, but Info/XMP metadata strip requires exiftool.");
            return;
        }

        var stagingPath = outputPath + ".qpdf.tmp";
        try
        {
            var qpdfArgs = QpdfCommandBuilder.BuildDeepCleanArgs(sourcePath, stagingPath);
            var qpdfRes = await _processRunner.RunAsync(qpdf, qpdfArgs, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (qpdfRes.TimedOut || (qpdfRes.ExitCode != 0 && qpdfRes.ExitCode != 3) || !File.Exists(stagingPath))
            {
                throw new InvalidOperationException($"QPDF failed while flattening PDF: {qpdfRes.StandardError.Trim()}");
            }

            var exifArgs = ExifToolCommandBuilder.BuildPdfMetadataStripArgs(stagingPath, outputPath);
            var exifRes = await _processRunner.RunAsync(exifTool, exifArgs, TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (exifRes.TimedOut || exifRes.ExitCode != 0 || !File.Exists(outputPath))
            {
                throw new InvalidOperationException($"ExifTool failed after QPDF rewrite: {exifRes.StandardError.Trim()}");
            }

            actions.Add("Flattened PDF incremental save history via QPDF and stripped remaining PDF metadata via ExifTool");
        }
        finally
        {
            if (File.Exists(stagingPath))
            {
                try { File.Delete(stagingPath); } catch (Exception) { }
            }
        }
    }

    private async Task CleanMediaAsync(
        string sourcePath,
        string outputPath,
        ICollection<string> actions,
        CancellationToken cancellationToken)
    {
        var ffmpeg = _toolLocator.ResolveToolPath("ffmpeg");
        if (ffmpeg is null)
        {
            throw new InvalidOperationException("ffmpeg is not available in tools/. Place ffmpeg.exe in tools/ to clean video and audio metadata losslessly.");
        }

        var args = FfmpegCommandBuilder.BuildLosslessStripArgs(sourcePath, outputPath);
        var res = await _processRunner.RunAsync(ffmpeg, args, TimeSpan.FromMinutes(5), cancellationToken).ConfigureAwait(false);
        if (res.TimedOut || res.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException($"FFmpeg failed while stripping container metadata: {res.StandardError.Trim()}");
        }

        actions.Add("Copied media streams losslessly via FFmpeg with all container metadata and chapters stripped");
    }

    public static MetadataDiffResult BuildDiff(
        MetadataInspectionResult before,
        MetadataInspectionResult after,
        IReadOnlyList<string> actions)
    {
        var entries = new List<MetadataDiffEntry>();
        var matchedAfterIndices = new HashSet<int>();

        var removedCount = 0;
        var preservedCount = 0;
        var remainingRiskCount = 0;

        foreach (var b in before.Fields)
        {
            var matchIdx = FindMatchingAfterFieldIndex(b, after.Fields, matchedAfterIndices);
            if (matchIdx < 0)
            {
                entries.Add(new MetadataDiffEntry(
                    b.Group,
                    b.Key,
                    b.Value,
                    AfterValue: null,
                    b.Category,
                    DiffChangeKind.Removed));
                removedCount++;
                continue;
            }

            matchedAfterIndices.Add(matchIdx);
            var a = after.Fields[matchIdx];

            if (!RiskClassifier.IsRiskCategory(a.Category))
            {
                entries.Add(new MetadataDiffEntry(
                    b.Group,
                    b.Key,
                    b.Value,
                    a.Value,
                    a.Category,
                    DiffChangeKind.Preserved));
                preservedCount++;
            }
            else if (string.Equals(b.Value, a.Value, StringComparison.Ordinal))
            {
                entries.Add(new MetadataDiffEntry(
                    b.Group,
                    b.Key,
                    b.Value,
                    a.Value,
                    a.Category,
                    DiffChangeKind.RemainingRisk));
                remainingRiskCount++;
            }
            else
            {
                entries.Add(new MetadataDiffEntry(
                    b.Group,
                    b.Key,
                    b.Value,
                    a.Value,
                    a.Category,
                    DiffChangeKind.Modified));
                remainingRiskCount++;
            }
        }

        for (var i = 0; i < after.Fields.Count; i++)
        {
            if (matchedAfterIndices.Contains(i))
            {
                continue;
            }

            var a = after.Fields[i];
            if (RiskClassifier.IsRiskCategory(a.Category))
            {
                entries.Add(new MetadataDiffEntry(
                    a.Group,
                    a.Key,
                    BeforeValue: null,
                    a.Value,
                    a.Category,
                    DiffChangeKind.RemainingRisk));
                remainingRiskCount++;
            }
            else
            {
                entries.Add(new MetadataDiffEntry(
                    a.Group,
                    a.Key,
                    BeforeValue: null,
                    a.Value,
                    a.Category,
                    DiffChangeKind.Preserved));
                preservedCount++;
            }
        }

        var isVerifiedClean = remainingRiskCount == 0 && after.DetectedRisks.Count == 0;
        return new MetadataDiffResult(
            entries,
            removedCount,
            preservedCount,
            remainingRiskCount,
            actions,
            isVerifiedClean);
    }

    private static int FindMatchingAfterFieldIndex(
        MetadataField before,
        IReadOnlyList<MetadataField> afterFields,
        IReadOnlySet<int> alreadyMatched)
    {
        for (var i = 0; i < afterFields.Count; i++)
        {
            if (alreadyMatched.Contains(i))
            {
                continue;
            }

            var candidate = afterFields[i];
            if (string.Equals(before.Group, candidate.Group, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(before.Key, candidate.Key, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        if (before.Category == RiskCategory.PreservedProfile)
        {
            for (var i = 0; i < afterFields.Count; i++)
            {
                if (alreadyMatched.Contains(i))
                {
                    continue;
                }

                var candidate = afterFields[i];
                if (candidate.Category == RiskCategory.PreservedProfile &&
                    string.Equals(before.Key, candidate.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static void TryDeletePartialOutput(string sourcePath, string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            var canonicalSource = Path.GetFullPath(sourcePath);
            var canonicalOutput = Path.GetFullPath(outputPath);
            if (!string.Equals(canonicalSource, canonicalOutput, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(canonicalOutput))
            {
                File.Delete(canonicalOutput);
            }
        }
        catch (Exception)
        {
            // Best-effort cleanup of incomplete output file only.
        }
    }
}
