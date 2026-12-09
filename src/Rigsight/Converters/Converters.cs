using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Apps;
using Rigsight.Core.Reports;
using Rigsight.Core.Settings;
using Rigsight.Services;

namespace Rigsight.Converters;

internal static class Brushes2
{
    public static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush FromHex(string hex, double opacity = 1)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Maps a temperature in °C to a color. ConverterParameter is "cool,good,warm" thresholds
/// (default "45,70,85"): below cool = blue, below good = green, below warm = amber, else red.
/// </summary>
public sealed class TempToBrushConverter : IValueConverter
{
    public static SolidColorBrush Cool => Controls.ChartPaint.ReadCool;
    public static SolidColorBrush Good => Controls.ChartPaint.ReadGood;
    public static SolidColorBrush Warm => Controls.ChartPaint.ReadWarm;
    public static SolidColorBrush Hot => Controls.ChartPaint.ReadHot;
    public static SolidColorBrush None => Controls.ChartPaint.Faint;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double c || double.IsNaN(c)) return None;

        double cool = 45, good = 70, warm = 85;
        if (parameter is string p && p.Split(',') is { Length: 3 } parts)
        {
            cool = double.Parse(parts[0], CultureInfo.InvariantCulture);
            good = double.Parse(parts[1], CultureInfo.InvariantCulture);
            warm = double.Parse(parts[2], CultureInfo.InvariantCulture);
        }
        return c < cool ? Cool : c < good ? Good : c < warm ? Warm : Hot;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A temperature's colour by steps that come with the reading (All sensors: each part has its own): the value, then "45,70,85".</summary>
public sealed class ScaledTempBrushConverter : IMultiValueConverter
{
    private static readonly TempToBrushConverter Temp = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [var value, var scale, ..] ? Temp.Convert(value, targetType, scale as string, culture) : TempToBrushConverter.None;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>A device's battery by how it's doing (see <see cref="Units.BatteryState"/>): green, amber at 15% or less, red at 5% or less.</summary>
public sealed class BatteryBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double v && double.IsFinite(v)
            ? Application.Current.TryFindResource(Units.BatteryState(v) switch { 0 => "HotBrush", 1 => "WarmBrush", _ => "GoodBrush" }) ?? Binding.DoNothing
            : Binding.DoNothing;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A reading as the taskbar shows it ("62", "1.2k"): bind the sensor's Kind, then its Value.</summary>
public sealed class TrayTextConverter : IMultiValueConverter
{
    /// <summary>Kind and Value; with the parameter "strip", as the taskbar strip shows it (with a short unit).</summary>
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [SensorKind kind, var value, ..]
            ? parameter as string == "strip" ? Units.StripText(kind, value as double?) : Units.TrayText(kind, value as double?)
            : "–";

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>How full a taskbar reading is, 0 to 1, for its level, blocks or ring (see <see cref="TrayParts.Fill"/>): bind its Value.</summary>
public sealed class TrayFillConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (double)TrayParts.Fill(value as double?);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// A taskbar reading's colour: a temperature's (as everywhere), otherwise the taskbar's text colour. Kind, Value, and
/// optionally whether the taskbar is light (else the app's text colour) and whether it's in grayscale (temperatures too
/// in the text colour).
/// </summary>
public sealed class TrayBrushConverter : IMultiValueConverter
{
    private static readonly TempToBrushConverter Temp = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [SensorKind kind, var value, ..]) return TempToBrushConverter.None;
        bool gray = values is [_, _, _, true, ..];
        // A colour picked for the number (Taskbar page): made readable on this taskbar, as the agent draws it.
        if (!gray && value is double && values is [_, _, var lightValue, _, string picked, ..] && TrayColors.Parse(picked) is { } c)
        {
            var (r, g, b) = TrayColors.ForTaskbar(c, lightValue is true);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
        if (kind == SensorKind.Temperature && !gray) return Temp.Convert(value, targetType, null, culture);
        if (value is not double) return TempToBrushConverter.None;
        return values is [_, _, bool light, ..] ? light ? Brushes.Black : Brushes.White
            : Application.Current.TryFindResource("TextBrush") ?? Brushes.White;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>True when the bound value's string form equals ConverterParameter. Used for radio-button groups.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is null) return Binding.DoNothing;
        var s = parameter.ToString()!;
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (type == typeof(string)) return s;
        if (type.IsEnum) return Enum.Parse(type, s);
        return System.Convert.ChangeType(s, type, CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// A sidebar entry's icon: an icon-font character, the drawn fan for "fan" (the font has none), or the network screen for
/// "network" (a size smaller, see NetworkIcon).
/// </summary>
public sealed class NavIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as string) switch
    {
        "fan" => Application.Current.FindResource("FanIcon"),
        "network" => Application.Current.FindResource("NetworkIcon"),
        "ai" => Application.Current.FindResource("AiIconInk"),
        _ => value,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Visible when the value's string form equals ConverterParameter.</summary>
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Bool (or non-null / non-empty / non-zero) to Visibility. ConverterParameter "Invert" flips it.</summary>
public sealed class VisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool visible = value switch
        {
            bool b => b,
            string s => !string.IsNullOrEmpty(s),
            int i => i != 0,
            double d => d != 0 && !double.IsNaN(d),
            System.Collections.ICollection c => c.Count > 0,
            null => false,
            _ => true,
        };
        if (parameter as string == "Invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Scales a numeric value by ConverterParameter (e.g. percentage → pixel height).</summary>
public sealed class ScaleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double v = value switch { double d when !double.IsNaN(d) => d, float f => f, int i => i, _ => 0 };
        double factor = parameter is string p ? double.Parse(p, CultureInfo.InvariantCulture) : 1;
        return Math.Max(0, v * factor);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Seconds → "4h 05m".</summary>
public sealed class DurationConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double s ? (s <= 0 && parameter as string == "Dash" ? "—" : Units.Duration(s)) : "—";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>°C → "46°" in the user's unit.</summary>
public sealed class TempShortConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Units.TempShort(value as double?);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>MB → "1.2 GB".</summary>
public sealed class MegabytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double mb ? Units.Megabytes(mb) : "—";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Bytes (long) → "12.3 GB".</summary>
public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        long l => Units.Bytes(l),
        double d => Units.Bytes(d),
        _ => "—",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Exe path → app icon.</summary>
public sealed class IconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => IconCache.Get(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>AppCategory → its color (ConverterParameter "Soft" for a translucent version).</summary>
public sealed class CategoryBrushConverter : IValueConverter
{
    // For the current theme only: a picked accent turns the categories into its shades.
    private static readonly Dictionary<(AppCategory, bool), SolidColorBrush> Cache = [];
    private static int _cacheTheme = -1;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var category = value is AppCategory c ? c : AppCategory.Other;
        bool soft = parameter as string == "Soft";
        // "Bar": a plain list of apps with a bar each (Home). With an accent picked the bars are all the accent: the
        // categories' lighter and deeper shades, with nothing beside them to say what they stand for, read as a fault.
        if (parameter as string == "Bar" && ThemeManager.AccentTakesOver && Application.Current?.TryFindResource("AccentBrush") is SolidColorBrush accent)
            return accent;
        if (_cacheTheme != ThemeManager.Version)
        {
            Cache.Clear();
            _cacheTheme = ThemeManager.Version;
        }
        if (!Cache.TryGetValue((category, soft), out var brush))
            Cache[(category, soft)] = brush = Brushes2.FromHex(ThemeManager.CategoryHex(category), soft ? 0.16 : 1);
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>AppCategory → "Games", "Browsing"…</summary>
/// <summary>An app's first letter, for the placeholder shown when it has no icon.</summary>
public sealed class InitialConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && s.TrimStart() is { Length: > 0 } name ? char.ToUpperInvariant(name[0]).ToString() : "?";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class CategoryLabelConverter : IValueConverter
{
    public static string Label(AppCategory c) => AppCatalog.Label(c);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is AppCategory c ? AppCatalog.Label(c) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Insight tone → accent color.</summary>
public sealed class ToneBrushConverter : IValueConverter
{
    private static SolidColorBrush Neutral => Controls.ChartPaint.CpuBrush;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InsightTone.Good => TempToBrushConverter.Good,
        InsightTone.Warn => TempToBrushConverter.Warm,
        InsightTone.Hot => TempToBrushConverter.Hot,
        _ => Neutral,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Crash severity → colour (blue screen red, serious orange, app crash amber, power loss while asleep grey).
/// ConverterParameter "soft" gives the faint background version.</summary>
public sealed class SeverityBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var brush = (SolidColorBrush)(value switch
        {
            Models.CrashSeverity.Critical => Controls.CrashStrip.CriticalBrush,
            Models.CrashSeverity.Serious => Controls.CrashStrip.SeriousBrush,
            Models.CrashSeverity.Minor => Controls.CrashStrip.MinorBrush,
            _ => Controls.CrashStrip.InfoBrush,
        });
        if (parameter as string != "soft") return brush;
        var soft = new SolidColorBrush(brush.Color) { Opacity = 0.14 };
        soft.Freeze();
        return soft;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// The colour of a kind of reading (a <see cref="SensorKind"/>) or of a piece of hardware (its type name, "Cpu",
/// "GpuNvidia"…), from the current theme's palette: temperatures orange, load blue, clocks purple, power amber,
/// voltages cyan, fans green, data pink; CPU blue, GPU green, memory purple, drives cyan, the board orange.
/// ConverterParameter "soft" gives the faint background version for chips.
/// </summary>
public sealed class KindBrushConverter : IValueConverter
{
    // For the current theme only: a theme change starts it afresh (keeping every theme's would grow with each change).
    private static readonly Dictionary<(string Key, bool Soft), SolidColorBrush> Cache = [];
    private static int _cacheTheme = -1;

    // A tag's colour says what kind of thing it is, so none is green, amber, orange or red (those say how a reading is doing).
    public static string ColorKey(object? value) => value switch
    {
        SensorKind.Temperature => "MutedColor",
        SensorKind.Load => "CpuColor",
        SensorKind.Clock or SensorKind.Frequency or SensorKind.Timing => "PurpleColor",
        SensorKind.Power or SensorKind.Energy or SensorKind.Current => "MutedColor",
        SensorKind.Voltage => "SkyColor",
        SensorKind.Fan or SensorKind.Flow or SensorKind.Control => "MutedColor",
        SensorKind.Data or SensorKind.SmallData or SensorKind.Throughput => "PinkColor",
        SensorKind => "MutedColor",
        "Cpu" => "CpuColor",
        "GpuNvidia" or "GpuAmd" or "GpuIntel" => "GpuColor",
        "Memory" => "PurpleColor",
        "Storage" => "SkyColor",
        "Motherboard" or "SuperIO" or "EmbeddedController" => "MutedColor",
        "Cooler" => "MutedColor",
        "Psu" or "Battery" => "MutedColor",
        "Network" => "PinkColor",
        _ => "MutedColor",
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = ColorKey(value);
        bool soft = parameter as string == "soft";
        if (_cacheTheme != ThemeManager.Version)
        {
            Cache.Clear();
            _cacheTheme = ThemeManager.Version;
        }
        var cacheKey = (key, soft);
        if (!Cache.TryGetValue(cacheKey, out var brush))
        {
            var color = Application.Current.TryFindResource(key) is Color c ? c : Colors.Gray;
            brush = new SolidColorBrush(color) { Opacity = soft ? 0.14 : 1 };
            brush.Freeze();
            Cache[cacheKey] = brush;
        }
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A palette brush by its key ("HotBrush"…), looked up in the current theme.</summary>
/// <summary>
/// The colour of how sure a crash's finding is ("Named" green, "Likely" the text's own, "Possible" amber, "NotEnough"
/// grey: none of them a part's colour, which a picked accent takes over), or
/// with the parameter "soft" a faint wash of it for the chip's background. Also takes a palette brush's name.
/// </summary>
public sealed class SureBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = (value as string) switch { "Named" => "GoodBrush", "Likely" => "TextBrush", "Possible" => "WarmBrush", "NotEnough" => "MutedBrush", string other => other, _ => "MutedBrush" };
        var brush = ResourceBrushConverter.Of(key);
        // "soft": a square behind an icon; "tint": Timeline's icon squares, a little stronger (approved mock-up timeline-colours v3).
        double opacity = (parameter as string) switch { "soft" => 0.15, "tint" => 0.18, _ => 1 };
        if (opacity == 1 || brush is not SolidColorBrush solid) return brush;
        var soft = new SolidColorBrush(solid.Color) { Opacity = opacity };
        soft.Freeze();
        return soft;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ResourceBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key ? Of(key) : null;

    /// <summary>A theme brush by its name ("CpuBrush"), or a colour written out ("#3DDC97": an app category's own).</summary>
    public static Brush? Of(string key)
    {
        if (!key.StartsWith('#')) return Application.Current?.TryFindResource(key) as Brush;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Bytes as "6.1 GB"; a dash for none or nothing recorded.</summary>
public sealed class DataSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long bytes && bytes >= 1024 * 1024 ? Units.Data(bytes) : "–";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// The colour of a line's icon on Home and Reports: amber, red or green when the line itself warns or reassures, else
/// by what it is about (games green, internet cyan, time purple…), so a list of them isn't one column of blue.
/// </summary>
public sealed class InsightBrushConverter : IValueConverter
{
    public static string KeyOf(Core.Reports.Insight insight) => insight.Tone switch
    {
        Core.Reports.InsightTone.Good => "GoodBrush",
        Core.Reports.InsightTone.Warn => "WarmBrush",
        Core.Reports.InsightTone.Hot => "HotBrush",
        _ => insight.Key switch
        {
            "power-cuts" or "pc-problems" => "MutedBrush",
            Rigsight.Core.Reports.UsualLines.SoonKey or Rigsight.Core.Reports.UsualLines.UnreadKey or "drive-use-gap" => "FaintBrush",
            "gaming" or "game-heat" => ThemeManager.CategoryHex(Core.Settings.AppCategory.Game),
            "stretch" or "span" or "early" or "away" or "streak" => "PurpleBrush",
            "memory" or "idle-app" or "background-work" => ThemeManager.CategoryHex(Core.Settings.AppCategory.Media),
            { } key when key.StartsWith("net-", StringComparison.Ordinal) => "GpuBrush",
            _ => "CpuBrush",
        },
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Core.Reports.Insight insight ? ResourceBrushConverter.Of(KeyOf(insight)) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Percent (0–100) of a value relative to ConverterParameter maximum, used for simple bars.</summary>
public sealed class FractionConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double v || values[1] is not double max || max <= 0) return 0.0;
        return Math.Clamp(v / max * 100, 0, 100);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>A date and time in the 12-hour format given as the parameter ("ddd h:mm tt"), written in the clock picked (see <see cref="TimeText"/>).</summary>
public sealed class TimeFormatConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime t && parameter is string format ? TimeText.At(t, format, culture) : value?.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A share (0 to 1) as a star width, for a bar drawn as two grid columns; "rest" gives what's left of it.</summary>
public sealed class ShareStarConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double share = value is double d && double.IsFinite(d) ? Math.Clamp(d, 0, 1) : 0;
        return new GridLength(parameter as string == "rest" ? 1 - share : share, GridUnitType.Star);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Black or white, whichever reads on the brush given (a source pill's circle): its tones turn into lighter and deeper
/// shades of a picked accent, so a fixed black (or the accent's own text colour) didn't read on all of them.
/// </summary>
public sealed class InkOnConverter : IValueConverter
{
    private static readonly SolidColorBrush Dark = Freeze(Color.FromRgb(0x0B, 0x0E, 0x14)), Light = Freeze(Colors.White);

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is SolidColorBrush { Color: var c } && !ReadsDark(c) ? Light : Dark;

    /// <summary>
    /// Dark text reads better than white on <paramref name="c"/>: whichever has the higher contrast (WCAG's ratio). On
    /// the CPU blue that's dark (6.7 against 3.1), where the accent buttons' own rule would have picked white.
    /// </summary>
    public static bool ReadsDark(Color c)
    {
        double l = Luminance(c);
        return (l + 0.05) / 0.05 >= 1.05 / (l + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>
    /// Dark or white text for a fill that runs through <paramref name="behind"/> (a gradient's stops): whichever reads
    /// better at its worst point. The Plans screen's blue-to-violet read dark in Dark (6:1, 7.5:1) but white in Light, whose
    /// blue and violet are deeper (dark 3.8:1 and 3.4:1, white 5.2:1 and 5.7:1), and a picked accent changes both.
    /// </summary>
    public static Color InkFor(params Color[] behind)
    {
        double dark = Luminance(Color.FromRgb(0x0B, 0x0E, 0x14));
        double worstDark = behind.Min(c => (Luminance(c) + 0.05) / (dark + 0.05));
        double worstWhite = behind.Min(c => 1.05 / (Luminance(c) + 0.05));
        return worstDark >= worstWhite ? Color.FromRgb(0x0B, 0x0E, 0x14) : Colors.White;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// All pages' columns from the width it has: three where each tile's one line fits beside its switch, two in a narrower
/// window (Spanish lines are longer: at the narrowest window three columns cut them short).
/// </summary>
public sealed class TileColumnsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is double width && width > 0 && width < 1080 ? 2 : 3;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
