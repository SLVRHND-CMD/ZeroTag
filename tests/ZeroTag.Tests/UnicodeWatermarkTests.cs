using Xunit;
using ZeroTag.Core.Inspection;
using ZeroTag.Core.Sanitization;

namespace ZeroTag.Tests;

public sealed class UnicodeWatermarkTests
{
    [Fact]
    public void StripWatermarks_RemovesInvisibleWatermarks_WhilePreservingEmojiSequences()
    {
        // Contains ZWSP (\u200B), ZWNJ (\u200C), non-leading BOM (\uFEFF), Bidi override (\u202E),
        // Unicode Tag characters (U+E0061 'a', U+E0069 'i'), plus legitimate emoji ZWJ & VS16.
        var tagA = char.ConvertFromUtf32(0xE0061);
        var tagI = char.ConvertFromUtf32(0xE0069);
        var input = $"AI\u200B generated\u200C text\uFEFF with\u202E watermarks{tagA}{tagI} — Family: 👨‍👩‍👧‍👦 Coder: 👩‍💻 Heart: ❤️";

        var findings = UnicodeWatermarkInspector.FindWatermarks(input);
        Assert.True(findings.Count >= 6);

        var (cleaned, removedCount) = UnicodeWatermarkScrubber.StripWatermarks(input);

        Assert.Equal(findings.Count, removedCount);
        Assert.Equal("AI generated text with watermarks — Family: 👨‍👩‍👧‍👦 Coder: 👩‍💻 Heart: ❤️", cleaned);
        Assert.Empty(UnicodeWatermarkInspector.FindWatermarks(cleaned));
    }

    [Fact]
    public void Inspector_FlagsOrphanedVariationSelectorOnAsciiLetter_ButAllowsHeartVs16()
    {
        var text = "clean ❤️ vs watermarked a\uFE0Fb";
        var findings = UnicodeWatermarkInspector.FindWatermarks(text);

        var single = Assert.Single(findings);
        Assert.Equal(0xFE0F, single.CodePoint);

        var (cleaned, count) = UnicodeWatermarkScrubber.StripWatermarks(text);
        Assert.Equal(1, count);
        Assert.Equal("clean ❤️ vs watermarked ab", cleaned);
    }
}
