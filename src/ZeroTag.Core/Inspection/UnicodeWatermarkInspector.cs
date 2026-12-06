using System.Text;
using ZeroTag.Core.Models;

namespace ZeroTag.Core.Inspection;

/// <summary>
/// Detects invisible Unicode watermark codepoints (zero-width characters, Tag block, non-leading BOM,
/// soft hyphens, bidi overrides, and orphaned variation selectors) without flagging legitimate emoji sequences.
/// </summary>
public sealed class UnicodeWatermarkInspector
{
    public sealed record WatermarkMatch(int CodePoint, int Index, string Name);

    public async Task<IReadOnlyList<MetadataField>> InspectFileAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string content;
        try
        {
            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            content = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }

        return InspectText(content, sourceName: "UnicodeInspector");
    }

    public static IReadOnlyList<MetadataField> InspectText(string text, string sourceName = "UnicodeInspector")
    {
        var matches = FindWatermarks(text);
        if (matches.Count == 0)
        {
            return [];
        }

        var grouped = matches
            .GroupBy(static m => (m.CodePoint, m.Name))
            .Select(g => new MetadataField(
                Group: "Unicode",
                Key: $"Watermark:U+{g.Key.CodePoint:X4}",
                Value: $"{g.Key.Name} ({g.Count()} occurrence{(g.Count() == 1 ? "" : "s")})",
                Category: RiskCategory.UnicodeWatermark,
                Source: sourceName))
            .ToArray();

        return grouped;
    }

    public static IReadOnlyList<WatermarkMatch> FindWatermarks(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var runes = text.EnumerateRunes().ToArray();
        var matches = new List<WatermarkMatch>();

        for (var i = 0; i < runes.Length; i++)
        {
            var rune = runes[i];
            var cp = rune.Value;

            if (IsWatermarkCodePoint(runes, i, out var label))
            {
                matches.Add(new WatermarkMatch(cp, i, label));
            }
        }

        return matches;
    }

    public static bool IsWatermarkCodePoint(IReadOnlyList<Rune> runes, int index, out string label)
    {
        var cp = runes[index].Value;

        switch (cp)
        {
            case 0x200B:
                label = "Zero-Width Space (ZWSP)";
                return true;
            case 0x200C:
                label = "Zero-Width Non-Joiner (ZWNJ)";
                return true;
            case 0x200D:
                if (IsLegitimateEmojiZwj(runes, index))
                {
                    label = string.Empty;
                    return false;
                }
                label = "Zero-Width Joiner (ZWJ)";
                return true;
            case 0xFEFF:
                if (index == 0)
                {
                    label = string.Empty;
                    return false;
                }
                label = "Non-leading Byte Order Mark (BOM)";
                return true;
            case 0x2060:
                label = "Word Joiner (WJ)";
                return true;
            case 0x00AD:
                label = "Soft Hyphen (SHY)";
                return true;
            case 0x034F:
                label = "Combining Grapheme Joiner (CGJ)";
                return true;
            case 0x180E:
                label = "Mongolian Vowel Separator";
                return true;
            case >= 0x202A and <= 0x202E:
                label = "Bidi Embedding/Override";
                return true;
            case >= 0x2066 and <= 0x2069:
                label = "Bidi Isolate";
                return true;
            case >= 0xE0000 and <= 0xE007F:
                label = "Unicode Tag Character (Invisible ASCII Steganography)";
                return true;
            case 0xFE0F:
                if (index > 0 && IsEmojiBaseRune(runes[index - 1].Value))
                {
                    label = string.Empty;
                    return false;
                }
                label = "Orphaned Variation Selector-16";
                return true;
            case >= 0xFE00 and <= 0xFE0E:
            case >= 0xE0100 and <= 0xE01EF:
                label = "Variation Selector Watermark";
                return true;
            default:
                label = string.Empty;
                return false;
        }
    }

    private static bool IsLegitimateEmojiZwj(IReadOnlyList<Rune> runes, int zwjIndex)
    {
        if (zwjIndex <= 0 || zwjIndex >= runes.Count - 1)
        {
            return false;
        }

        // Look behind across optional VS16 (U+FE0F) or keycap/skin-tone modifiers
        var prevIndex = zwjIndex - 1;
        if (prevIndex > 0 && runes[prevIndex].Value == 0xFE0F)
        {
            prevIndex--;
        }

        var prevCp = runes[prevIndex].Value;
        var nextCp = runes[zwjIndex + 1].Value;

        return IsEmojiBaseRune(prevCp) && IsEmojiBaseRune(nextCp);
    }

    private static bool IsEmojiBaseRune(int cp) =>
        cp is (>= 0x1F1E6 and <= 0x1FAFF)
            or (>= 0x2600 and <= 0x27BF)
            or (>= 0x2300 and <= 0x23FF)
            or (>= 0x2B00 and <= 0x2BFF)
            or 0x20E3
            or 0x203C
            or 0x2049
            or 0x2122
            or 0x2139
            or (>= 0x2194 and <= 0x21AA)
            or (>= 0x25AA and <= 0x25FE)
            or 0x3030
            or 0x303D
            or 0x3297
            or 0x3299;
}
