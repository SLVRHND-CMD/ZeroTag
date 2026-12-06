using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ZeroTag.Core.Models;

namespace ZeroTag.App.Converters;

public sealed class RiskCategoryToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RiskCategory category)
        {
            return string.Empty;
        }

        return category switch
        {
            RiskCategory.AiC2pa => "AI / C2PA",
            RiskCategory.AiPrompt => "AI Prompt",
            RiskCategory.GpsExif => "GPS / EXIF",
            RiskCategory.HiddenRevisions => "Hidden Revisions",
            RiskCategory.UnicodeWatermark => "! Unicode",
            RiskCategory.NtfsAds => "ADS",
            RiskCategory.GeneralMetadata => "Metadata",
            RiskCategory.PreservedProfile => "Preserved",
            _ => category.ToString()
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class RiskCategoryToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush AiC2paFg = Create(0xA5, 0xB4, 0xFC);
    private static readonly SolidColorBrush AiPromptFg = Create(0xE8, 0x9B, 0xC6);
    private static readonly SolidColorBrush GpsExifFg = Create(0xD4, 0xB4, 0x75);
    private static readonly SolidColorBrush RevisionsFg = Create(0xE2, 0xA8, 0x78);
    private static readonly SolidColorBrush UnicodeFg = Create(0xF8, 0x71, 0x71);
    private static readonly SolidColorBrush AdsFg = Create(0x93, 0xC5, 0xFD);
    private static readonly SolidColorBrush GeneralFg = Create(0xA1, 0xA1, 0xAA);
    private static readonly SolidColorBrush PreservedFg = Create(0x4A, 0xDE, 0x80);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RiskCategory category)
        {
            return GeneralFg;
        }

        return category switch
        {
            RiskCategory.AiC2pa => AiC2paFg,
            RiskCategory.AiPrompt => AiPromptFg,
            RiskCategory.GpsExif => GpsExifFg,
            RiskCategory.HiddenRevisions => RevisionsFg,
            RiskCategory.UnicodeWatermark => UnicodeFg,
            RiskCategory.NtfsAds => AdsFg,
            RiskCategory.PreservedProfile => PreservedFg,
            _ => GeneralFg
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Create(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class RiskCategoryToBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush AiC2paBg = Create(0x23, 0x24, 0x38);
    private static readonly SolidColorBrush AiPromptBg = Create(0x2D, 0x20, 0x2A);
    private static readonly SolidColorBrush GpsExifBg = Create(0x2B, 0x26, 0x1D);
    private static readonly SolidColorBrush RevisionsBg = Create(0x2D, 0x23, 0x1C);
    private static readonly SolidColorBrush UnicodeBg = Create(0x3B, 0x18, 0x1A);
    private static readonly SolidColorBrush AdsBg = Create(0x1D, 0x27, 0x36);
    private static readonly SolidColorBrush GeneralBg = Create(0x26, 0x26, 0x2A);
    private static readonly SolidColorBrush PreservedBg = Create(0x16, 0x2B, 0x22);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RiskCategory category)
        {
            return GeneralBg;
        }

        return category switch
        {
            RiskCategory.AiC2pa => AiC2paBg,
            RiskCategory.AiPrompt => AiPromptBg,
            RiskCategory.GpsExif => GpsExifBg,
            RiskCategory.HiddenRevisions => RevisionsBg,
            RiskCategory.UnicodeWatermark => UnicodeBg,
            RiskCategory.NtfsAds => AdsBg,
            RiskCategory.PreservedProfile => PreservedBg,
            _ => GeneralBg
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Create(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long bytes)
        {
            return "0 B";
        }

        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024)
        {
            return $"{kb:0.#} KB";
        }

        double mb = kb / 1024.0;
        if (mb < 1024)
        {
            return $"{mb:0.0} MB";
        }

        double gb = mb / 1024.0;
        return $"{gb:0.##} GB";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is bool b ? !b : false;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasValue = value is string s ? !string.IsNullOrWhiteSpace(s) : value is not null;
        if (Invert)
        {
            hasValue = !hasValue;
        }
        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class IntGreaterThanZeroToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var positive = value is int i && i > 0;
        if (Invert)
        {
            positive = !positive;
        }
        return positive ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EqualityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null && targetType.IsEnum)
        {
            return Enum.Parse(targetType, parameter.ToString()!, ignoreCase: true);
        }

        if (value is true && parameter is not null && targetType == typeof(string))
        {
            return parameter.ToString()!;
        }

        return Binding.DoNothing;
    }
}

public sealed class DiffKindToPrefixConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DiffChangeKind kind)
        {
            return " ";
        }

        return kind switch
        {
            DiffChangeKind.Removed => "-",
            DiffChangeKind.Preserved => "=",
            DiffChangeKind.Modified => "~",
            DiffChangeKind.RemainingRisk => "!",
            _ => " "
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class DiffKindToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush RemovedBrush = Create(0xFB, 0x71, 0x85);
    private static readonly SolidColorBrush PreservedBrush = Create(0x4A, 0xDE, 0x80);
    private static readonly SolidColorBrush ModifiedBrush = Create(0xFB, 0xBF, 0x24);
    private static readonly SolidColorBrush RemainingBrush = Create(0xF8, 0x71, 0x71);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DiffChangeKind kind)
        {
            return PreservedBrush;
        }

        return kind switch
        {
            DiffChangeKind.Removed => RemovedBrush,
            DiffChangeKind.Preserved => PreservedBrush,
            DiffChangeKind.Modified => ModifiedBrush,
            DiffChangeKind.RemainingRisk => RemainingBrush,
            _ => PreservedBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Create(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class DiffKindToBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush RemovedBg = Create(0x2D, 0x19, 0x1B);
    private static readonly SolidColorBrush PreservedBg = Create(0x16, 0x27, 0x20);
    private static readonly SolidColorBrush ModifiedBg = Create(0x2D, 0x23, 0x16);
    private static readonly SolidColorBrush RemainingBg = Create(0x3B, 0x18, 0x1A);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DiffChangeKind kind)
        {
            return PreservedBg;
        }

        return kind switch
        {
            DiffChangeKind.Removed => RemovedBg,
            DiffChangeKind.Preserved => PreservedBg,
            DiffChangeKind.Modified => ModifiedBg,
            DiffChangeKind.RemainingRisk => RemainingBg,
            _ => PreservedBg
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Create(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
