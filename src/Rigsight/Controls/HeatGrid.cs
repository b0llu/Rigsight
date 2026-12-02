using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Models;

namespace Rigsight.Controls;

/// <summary>
/// The last seven days hour by hour (the Temperatures page): a box for each hour, coloured by the CPU's or the GPU's
/// average over it, in the steps the rest of the app colours a temperature by (by the hour's highest reading, a spike
/// of a second when an app opened turned a whole hour of browsing amber). An hour with nothing recorded is an empty
/// box. Like every chart it answers the pointer: the hour, both averages with their highs, and the app in front.
/// </summary>
public sealed class HeatGrid : FrameworkElement
{
    public static readonly DependencyProperty HoursProperty = DependencyProperty.Register(
        nameof(Hours), typeof(IReadOnlyList<HeatHour>), typeof(HeatGrid), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HeatGrid)d)._byHour = null));

    /// <summary>The last day shown (the bottom row).</summary>
    public static readonly DependencyProperty LastDayProperty = DependencyProperty.Register(
        nameof(LastDay), typeof(DateTime), typeof(HeatGrid), new FrameworkPropertyMetadata(DateTime.Today, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<HeatHour>? Hours { get => (IReadOnlyList<HeatHour>?)GetValue(HoursProperty); set => SetValue(HoursProperty, value); }
    public DateTime LastDay { get => (DateTime)GetValue(LastDayProperty); set => SetValue(LastDayProperty, value); }

    public const int Days = 7;
    private const double Left = 38, Foot = 20, Gap = 2;

    private Dictionary<DateTime, HeatHour>? _byHour;
    private Dictionary<DateTime, HeatHour> ByHour => _byHour ??= (Hours ?? []).GroupBy(h => h.Hour).ToDictionary(g => g.Key, g => g.First());

    private readonly RichPopup _tip;
    private (int Row, int Hour)? _hover;

    public HeatGrid()
    {
        _tip = new RichPopup(this);
        // A page switched away under a resting pointer takes the chart with it and no "mouse left" is said.
        Unloaded += (_, _) => HideTip();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideTip(); };
    }

    private void HideTip()
    {
        _hover = null;
        _tip.Hide();
    }

    private DateTime DayOf(int row) => LastDay.Date.AddDays(row - (Days - 1));
    private (double W, double H) Cell => (Math.Max(1, (ActualWidth - Left) / 24), Math.Max(1, (ActualHeight - Foot) / Days));

    /// <summary>The hotter of the two against each one's own steps: 0 cool, 1 fine, 2 warm, 3 hot (null: nothing read).</summary>
    internal static int? Level(HeatHour hour)
    {
        static int Of(double c, double cool, double good, double warm) => c < cool ? 0 : c < good ? 1 : c < warm ? 2 : 3;
        int? cpu = hour.Cpu is double c ? Of(c, 45, 70, 85) : null, gpu = hour.Gpu is double g ? Of(g, 45, 70, 83) : null;
        return cpu is null ? gpu : gpu is null ? cpu : Math.Max(cpu.Value, gpu.Value);
    }

    /// <summary>"Thu 7 PM · CPU 66° (up to 74°), GPU 68° · Apex Legends", or that nothing was recorded then.</summary>
    internal static string TipOf(DateTime hour, HeatHour? read)
    {
        string when = hour.ToString(TimeText.Fit("ddd h tt"), CultureInfo.CurrentCulture);
        // No hour on record: Rigsight wasn't recording; an hour with no temperature in it: it was, and read none.
        if (read is null) return $"{when} · {Wording.NotRecorded}";
        if (read.Cpu is null && read.Gpu is null) return $"{when} · {Wording.NoReading}";
        // The highest beside the average only where it says more (it rounds to another figure).
        static string? Part(string name, double? average, double? high) => average is not double a ? null
            : high is double h && Units.TempShort(h) != Units.TempShort(a) ? Lang.T($"{name} {Units.TempShort(a)} (up to {Units.TempShort(h)})") : $"{name} {Units.TempShort(a)}";
        string temps = string.Join(", ", new[] { Part("CPU", read.Cpu, read.CpuHigh), Part("GPU", read.Gpu, read.GpuHigh) }.Where(t => t is not null));
        return read.App is null ? $"{when} · {temps}" : $"{when} · {temps} · {read.App}";
    }

    /// <summary>
    /// An hour's hover (1.24, as the other charts'): when, what was in front, the CPU's and the GPU's average with their
    /// highest, and the week's warmest hour to set it against.
    /// </summary>
    internal RichTip RichTipOf(DateTime hour, HeatHour? read)
    {
        var culture = CultureInfo.CurrentCulture;
        string title = Lang.T($"{hour.ToString("dddd d MMM", culture)}, {TimeText.At(hour, "h tt")} to {TimeText.At(hour.AddHours(1), "h tt")}");
        if (read is null) return new RichTip(title) { Big = Wording.NotRecorded };
        if (read.Cpu is null && read.Gpu is null) return new RichTip(title) { Big = Wording.NoReading };
        var rows = new List<RichRow>();
        void Part(string name, Brush dot, double? average, double? high)
        {
            if (average is not double a) return;
            rows.Add(new RichRow(dot, name, Units.TempShort(a), high is double h && Units.TempShort(h) != Units.TempShort(a) ? Lang.T($"up to {Units.TempShort(h)}") : null));
        }
        Part("CPU", ChartPaint.CpuBrush, read.Cpu, read.CpuHigh);
        Part("GPU", ChartPaint.Brush(ChartPaint.Gpu), read.Gpu, read.GpuHigh);
        // The warmest by whichever of the two was higher.
        var warmest = (Hours ?? []).Where(x => x.Cpu is not null || x.Gpu is not null).MaxBy(x => Math.Max(x.Cpu ?? 0, x.Gpu ?? 0));
        return new RichTip(title)
        {
            Sub = read.App is { Length: > 0 } app ? Lang.T($"{app} in front") : Lang.T("No app in front for long"),
            SubIcon = read.App is { Length: > 0 } name ? Services.IconCache.Get(read.AppPath) is { } img ? new RichIcon(Image: img) : new RichIcon(Letter: name[..1].ToUpperInvariant()) : null,
            Rows = rows,
            Foot = warmest is null ? null : warmest.Hour == hour ? Lang.T("The warmest hour this week")
                : Lang.T($"The warmest hour this week was {warmest.Hour.ToString("dddd", culture)}, {TimeText.At(warmest.Hour, "h tt")}"),
        };
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        var (w, h) = Cell;
        int hour = (int)((p.X - Left) / w), row = (int)(p.Y / h);
        (int, int)? over = p.X >= Left && hour is >= 0 and < 24 && row is >= 0 and < Days ? (row, hour) : null;
        if (over == _hover) return;
        _hover = over;
        if (over is var (r, hr) && IsLoaded)
        {
            var at = DayOf(r).AddHours(hr);
            _tip.Show(RichTipOf(at, ByHour.GetValueOrDefault(at)), new Rect(Left + hr * w, r * h, w, h));
        }
        else _tip.Hide();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        HideTip();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent background so the whole area answers the pointer.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (ActualWidth < Left + 48 || ActualHeight < Foot + Days * 4) return;
        var (w, h) = Cell;
        var empty = ChartPaint.Track;
        var outline = new Pen(ChartPaint.TextBrush, 1);
        outline.Freeze();
        var steps = Steps();
        var hours = ByHour;
        for (int row = 0; row < Days; row++)
        {
            var day = DayOf(row);
            ChartPaint.Text(dc, this, day.ToString("ddd", CultureInfo.CurrentCulture), new Point(0, row * h + (h - Gap) / 2), 11, ChartPaint.Label);
            for (int hour = 0; hour < 24; hour++)
            {
                var box = new Rect(Left + hour * w, row * h, Math.Max(1, w - Gap), Math.Max(1, h - Gap));
                var brush = hours.TryGetValue(day.AddHours(hour), out var read) && Level(read) is int level ? steps[level] : empty;
                dc.DrawRoundedRectangle(brush, _hover == (row, hour) ? outline : null, box, 3, 3);
            }
        }
        // The hours along the foot, each at the left of its column.
        foreach (int hour in (int[])[0, 6, 12, 18])
        {
            ChartPaint.Text(dc, this, new DateTime(2000, 1, 1, hour, 0, 0).ToString(TimeText.Fit("h tt"), CultureInfo.CurrentCulture),
                new Point(Left + hour * w, ActualHeight - Foot + 4), 11, ChartPaint.Label, middle: false);
        }
    }

    /// <summary>The four steps' boxes: cool, fine, warm, hot (the key under the title draws the same).</summary>
    internal static Brush[] Steps() => [Tinted(ChartPaint.ReadCool, 0.5), Tinted(ChartPaint.ReadGood, 0.5), Tinted(ChartPaint.ReadWarm, 0.85), Tinted(ChartPaint.ReadHot, 1)];

    private static Brush Tinted(SolidColorBrush brush, double opacity)
    {
        var tinted = new SolidColorBrush(brush.Color) { Opacity = opacity };
        tinted.Freeze();
        return tinted;
    }
}

/// <summary>
/// The heat grid's key, in its legend row under the title (2026-12-02: the colours had none): a box in each step's own
/// colour with its name, Cool, Fine, Warm and Hot, the steps the rest of the app colours a temperature by.
/// </summary>
public sealed class HeatKey : FrameworkElement
{
    // With a context: "Hot" alone is already the hot spot's short name in the tray.
    private static string[] Names => [Lang.C("heat step", "Cool"), Lang.C("heat step", "Fine"), Lang.C("heat step", "Warm"), Lang.C("heat step", "Hot")];
    private const double Box = 9, Space = 7, Between = 22;

    protected override Size MeasureOverride(Size available) =>
        new(Names.Sum(n => Box + Space + ChartPaint.Width(this, n, 12, ChartPaint.Muted)) + Between * (Names.Length - 1), 18);

    protected override void OnRender(DrawingContext dc)
    {
        var steps = HeatGrid.Steps();
        double x = 0, mid = ActualHeight / 2;
        for (int i = 0; i < Names.Length; i++)
        {
            dc.DrawRoundedRectangle(steps[i], null, new Rect(x, mid - Box / 2, Box, Box), 2, 2);
            x += Box + Space;
            ChartPaint.Text(dc, this, Names[i], new Point(x, mid), 12, ChartPaint.Muted, middle: true);
            x += ChartPaint.Width(this, Names[i], 12, ChartPaint.Muted) + Between;
        }
    }
}
