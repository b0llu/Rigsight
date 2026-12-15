using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>What an <see cref="HourLine"/>'s figures are: it picks a round top for them and writes it at the top left.</summary>
public enum HourLineScale { Megabytes, Percent, Seconds }

/// <summary>
/// An app's figures on Processes, under an opened app: through today hour by hour as a line, or day by day: CPU time as
/// bars (<see cref="Bars"/>: time adds up), memory as a line through each day's average (<see cref="Centred"/>: a reading).
/// Drawn in the frame every chart has (one chart language, 2026-12-02): a dashed grid with its figures at the left, a
/// label under the points (<see cref="Labels"/>, as many as fit, the last always), a dashed line at the usual, a soft
/// fill under a line, and a hover lighting a bar's column or a line's thin guide. The top is a round figure, never under
/// 10% or 512 MB, so a rise from 0.3% to 3% isn't a cliff. A day nothing was recorded is a flat grey line at the foot.
/// </summary>
public sealed class HourLine : FrameworkElement
{
    /// <summary>The figure in each hour from midnight (or each day); null where nothing was recorded (the line breaks there).</summary>
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double?>), typeof(HourLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsualProperty = DependencyProperty.Register(
        nameof(Usual), typeof(double?), typeof(HourLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What each point's hover says; null for the memory's own ("3 PM · 1.1 GB").</summary>
    public static readonly DependencyProperty TipsProperty = DependencyProperty.Register(
        nameof(Tips), typeof(IReadOnlyList<string?>), typeof(HourLine), new FrameworkPropertyMetadata(null));

    /// <summary>Each value is a bar of its own (days), not a point on a line (hours).</summary>
    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(
        nameof(Bars), typeof(bool), typeof(HourLine), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The colour of the line or the bars; the text's own when not set.</summary>
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(HourLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What each point's hover says as a rich hover (1.24); null: <see cref="Tips"/>, or the memory's own.</summary>
    public static readonly DependencyProperty RichProperty = DependencyProperty.Register(
        nameof(Rich), typeof(IReadOnlyList<RichTip?>), typeof(HourLine), new PropertyMetadata(null));
    public IReadOnlyList<RichTip?>? Rich { get => (IReadOnlyList<RichTip?>?)GetValue(RichProperty); set => SetValue(RichProperty, value); }

    public IReadOnlyList<double?>? Values { get => (IReadOnlyList<double?>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double? Usual { get => (double?)GetValue(UsualProperty); set => SetValue(UsualProperty, value); }
    public IReadOnlyList<string?>? Tips { get => (IReadOnlyList<string?>?)GetValue(TipsProperty); set => SetValue(TipsProperty, value); }
    public bool Bars { get => (bool)GetValue(BarsProperty); set => SetValue(BarsProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>What's written under the points, one for each; empty: nothing.</summary>
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(
        nameof(Labels), typeof(IReadOnlyList<string>), typeof(HourLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<string>? Labels { get => (IReadOnlyList<string>?)GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }

    /// <summary>A line's points stand in the middle of their slots, under their labels (days), with a dot each.</summary>
    public static readonly DependencyProperty CentredProperty = DependencyProperty.Register(
        nameof(Centred), typeof(bool), typeof(HourLine), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Centred { get => (bool)GetValue(CentredProperty); set => SetValue(CentredProperty, value); }

    public static readonly DependencyProperty ScaleProperty = DependencyProperty.Register(
        nameof(Scale), typeof(HourLineScale), typeof(HourLine), new FrameworkPropertyMetadata(HourLineScale.Megabytes, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>What the figures are, for the round top and how it's written.</summary>
    public HourLineScale Scale { get => (HourLineScale)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    // The round tops: the smallest that holds the highest with a little room. The first is the least the chart shows.
    private static readonly double[] PercentTops = [10, 25, 50, 100];
    private static readonly double[] MegabyteTops = [512, 1024, 2048, 4096, 8192, 16384, 32768, 65536, 131072];
    private static readonly double[] SecondTops = [60, 300, 600, 1800, 3600, 7200, 14400, 28800, 57600, 86400, 172800, 345600];

    /// <summary>The chart's top for a highest of <paramref name="most"/>: a round figure, never under the first.</summary>
    internal static double TopFor(double most, HourLineScale scale)
    {
        var tops = scale switch { HourLineScale.Percent => PercentTops, HourLineScale.Seconds => SecondTops, _ => MegabyteTops };
        // A share of the CPU tops out at all of it, however close to it the highest comes.
        double want = scale == HourLineScale.Percent && most <= 100 ? Math.Min(most * 1.1, 100) : most * 1.1;
        foreach (double top in tops) if (top >= want) return top;
        return Math.Ceiling(want / tops[^1]) * tops[^1];
    }

    /// <summary>"10%", "2 GB", "30m": the top as it's written on the chart.</summary>
    internal static string TopText(double top, HourLineScale scale) => scale switch
    {
        HourLineScale.Percent => $"{top:0}%",
        HourLineScale.Seconds => Units.Duration(top),
        _ => Units.Megabytes(top),
    };

    private const double Top = 6, Foot = 20, Right = 4;

    private FormattedText Text(string text, Brush brush) => new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), TextSize.Mini, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>The chart's round top for its figures now.</summary>
    private double TopNow(IReadOnlyList<double?> values) => TopFor(Math.Max(values.Max(v => v ?? 0), Usual ?? 0), Scale);

    /// <summary>A grid line's figure: "0", "5%", "1 GB", "30m".</summary>
    private string Tick(double v) => v <= 0 ? "0" : TopText(v, Scale);

    /// <summary>Where the points go: right of the grid's figures, over the labels.</summary>
    private Rect Plot(IReadOnlyList<double?> values)
    {
        double top = TopNow(values);
        double left = Math.Ceiling(new[] { Tick(0), Tick(top / 2), Tick(top) }.Max(t => Text(t, ChartPaint.Label).Width)) + 8;
        return new Rect(left, Top, Math.Max(1, ActualWidth - left - Right), Math.Max(1, ActualHeight - Top - Foot));
    }

    private bool Slots => Bars || Centred;

    // Like every chart, it answers the pointer: the hour under it and what the app held then.
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Relative, IsHitTestVisible = false };
    private readonly RichToolTip _rich = new() { Placement = PlacementMode.Relative };
    private int _hover = -1;

    public HourLine()
    {

        KeptPicture.Keep(this);
        // A page switched away under a resting pointer takes the chart with it and no "mouse left" is said: the tip
        // (a window of its own) must not be left open behind it.
        Unloaded += (_, _) => HideTip();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideTip(); };
    }

    private void HideTip()
    {
        _hover = -1;
        _tip.IsOpen = false;
        _rich.IsOpen = false;
    }

    private double XOf(int i, int count, Rect plot) => Slots
        ? plot.Left + (i + 0.5) * plot.Width / Math.Max(1, count)
        : count < 2 ? plot.Left : plot.Left + plot.Width * i / (count - 1);

    /// <summary>The point or bar under <paramref name="x"/>.</summary>
    private int IndexAt(double x, int count, Rect plot) => Slots
        ? Math.Clamp((int)((x - plot.Left) / plot.Width * count), 0, count - 1)
        : Math.Clamp((int)Math.Round((x - plot.Left) / plot.Width * (count - 1)), 0, count - 1);

    private int Least => Slots ? 1 : 2;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Values is not { } values || values.Count < Least || ActualWidth < 4) return;
        double x = e.GetPosition(this).X;
        var plot = Plot(values);
        _hover = IndexAt(x, values.Count, plot);
        if (RichAt(_hover) is { } rich)
        {
            _tip.IsOpen = false;
            // Beside a bar's lit column, or a line's guide.
            var column = Column(_hover, values.Count, plot);
            ShowRich(rich, Bars ? column : new Rect(XOf(_hover, values.Count, plot) - 2, column.Top, 4, column.Height));
            InvalidateVisual();
            return;
        }
        _rich.IsOpen = false;
        _tip.Content = HoverText(_hover);
        _tip.PlacementTarget = this;
        _tip.HorizontalOffset = x + 12;
        _tip.VerticalOffset = -30;
        _tip.IsOpen = IsLoaded;
        InvalidateVisual();
    }

    internal RichTip? RichAt(int i) => Rich is { } rich && i >= 0 && i < rich.Count ? rich[i] : null;

    /// <summary>The point's own column: what lights under the pointer on bars.</summary>
    private Rect Column(int i, int count, Rect plot)
    {
        double slot = Slots ? plot.Width / Math.Max(1, count) : plot.Width / Math.Max(1, count - 1);
        return Rect.Intersect(new Rect(XOf(i, count, plot) - slot / 2, plot.Top, slot, plot.Height), plot);
    }

    /// <summary>The rich hover beside the lit column: at its right, or at its left where the window ends first.</summary>
    private void ShowRich(RichTip tip, Rect column)
    {
        _rich.Tip = tip;
        _rich.PlacementTarget = this;
        double x = column.Right + 12;
        if (Window.GetWindow(this) is { } window && TranslatePoint(new Point(x + RichHover.Width, 0), window).X > window.ActualWidth)
            x = column.Left - 12 - RichHover.Width;
        _rich.HorizontalOffset = x;
        _rich.VerticalOffset = 0;
        _rich.IsOpen = IsLoaded;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        HideTip();
        InvalidateVisual();
    }

    /// <summary>The point's own hover when given; else "3 PM · 1.1 GB", the hour now "Now", an hour with nothing recorded says so.</summary>
    internal string? HoverText(int hour)
    {
        if (Values is not { } values || hour < 0 || hour >= values.Count) return null;
        if (Tips is { } tips && hour < tips.Count) return tips[hour];
        string when = hour == values.Count - 1 ? Lang.T("Now") : DateTime.Today.AddHours(hour).ToString(TimeText.Fit("h tt"), System.Globalization.CultureInfo.CurrentCulture);
        return $"{when} · {(values[hour] is { } mb ? Units.Megabytes(mb) : Wording.NotRecorded)}";
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent background so the whole area answers the pointer.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Values is not { } values || values.Count < Least || ActualWidth < 60 || ActualHeight < 40) return;

        var plot = Plot(values);
        double top = TopNow(values);
        double floor = plot.Bottom;
        double YOf(double v) => floor - Math.Min(v, top) / top * plot.Height;

        // The dashed grid with its figures, as on every chart.
        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        grid.Freeze();
        foreach (double v in new[] { 0, top / 2, top })
        {
            double y = Math.Round(YOf(v)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Text(Tick(v), ChartPaint.Label);
            dc.DrawText(t, new Point(plot.Left - 8 - t.Width, y - t.Height / 2));
        }
        DrawLabels(dc, values.Count, plot);

        bool hovered = _hover >= 0 && _hover < values.Count;
        if (hovered && Bars) RichHover.Lit(dc, Column(_hover, values.Count, plot));

        if (Usual is { } usual && usual > 0)
        {
            var dashed = new Pen(ChartPaint.Muted, 1.2) { DashStyle = new DashStyle([4, 3], 0) };
            dashed.Freeze();
            double y = Math.Round(YOf(usual)) + 0.5;
            dc.PushOpacity(0.75);
            dc.DrawLine(dashed, new Point(plot.Left, y), new Point(plot.Right, y));
            dc.Pop();
        }

        var brush = Stroke ?? ChartPaint.TextBrush;
        if (Bars)
        {
            DrawBars(dc, values, brush, floor, YOf, plot);
            return;
        }

        var color = brush is SolidColorBrush solid ? solid.Color : ChartPaint.Res("TextColor", 0xFF);
        var at = new Point?[values.Count];
        for (int i = 0; i < values.Count; i++) if (values[i] is double v) at[i] = new Point(XOf(i, values.Count, plot), YOf(v));
        // Gentle curves where days sit close (a month), straight otherwise (one chart language).
        bool curve = Centred && values.Count > 10;
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            for (int i = 0; i < values.Count; i++)
            {
                if (at[i] is not { } first || i > 0 && at[i - 1] is not null) continue;
                int end = i;
                while (end + 1 < values.Count && at[end + 1] is not null) end++;
                var run = at[i..(end + 1)].Select(p => p!.Value).ToArray();
                double[]? slope = curve && run.Length > 2 ? ReadingChart.Slopes(run, _ => true) : null;
                l.BeginFigure(first, isFilled: false, isClosed: false);
                a.BeginFigure(new Point(first.X, floor), isFilled: true, isClosed: true);
                a.LineTo(first, isStroked: false, isSmoothJoin: false);
                for (int k = 1; k < run.Length; k++)
                {
                    if (slope is null)
                    {
                        l.LineTo(run[k], true, true);
                        a.LineTo(run[k], false, false);
                        continue;
                    }
                    double h = (run[k].X - run[k - 1].X) / 3;
                    Point c1 = new(run[k - 1].X + h, run[k - 1].Y + slope[k - 1] * h), c2 = new(run[k].X - h, run[k].Y - slope[k] * h);
                    l.BezierTo(c1, c2, run[k], true, true);
                    a.BezierTo(c1, c2, run[k], false, false);
                }
                // An hour or a day on its own between two gaps is a dot's worth of line.
                if (run.Length == 1) l.LineTo(new Point(first.X + 0.01, first.Y), true, false);
                a.LineTo(new Point(run[^1].X, floor), isStroked: false, isSmoothJoin: false);
            }
        }
        line.Freeze();
        area.Freeze();
        dc.DrawGeometry(ChartGeometry.FadeFill(color, 0.24), null, area);
        var pen = new Pen(brush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        var ringBrush = new SolidColorBrush(ChartPaint.Res("SurfaceColor", 0x0A));
        ringBrush.Freeze();
        if (Centred)
        {
            // A day's dot on each point, as on every chart of days.
            foreach (var p in at.OfType<Point>())
            {
                dc.DrawEllipse(ringBrush, null, p, 4.6, 4.6);
                dc.DrawEllipse(brush, null, p, 3.4, 3.4);
            }
        }
        else if (at[^1] is { } now)
        {
            // A dot at now, ringed in the card's colour so it stands off the line.
            var ring = new Pen(ringBrush, 1.5);
            ring.Freeze();
            dc.DrawEllipse(brush, ring, now, 3, 3);
        }

        if (hovered)
        {
            // A line's hover is a thin guide with a dot on the line (2026-12-02); the lit column is for bars.
            double x = Math.Round(XOf(_hover, values.Count, plot)) + 0.5;
            var guide = new Pen(ChartPaint.Cursor, 1);
            guide.Freeze();
            dc.DrawLine(guide, new Point(x, plot.Top), new Point(x, plot.Bottom));
            if (at[_hover] is { } p)
            {
                dc.DrawEllipse(ringBrush, null, p, 6, 6);
                dc.DrawEllipse(brush, null, p, 4, 4);
            }
        }
    }

    /// <summary>The labels under the points: every k-th from the last, k as small as lets them all fit, the last bright.</summary>
    private void DrawLabels(DrawingContext dc, int count, Rect plot)
    {
        if (Labels is not { Count: > 0 } labels) return;
        int n = Math.Min(labels.Count, count);
        if (n == 0) return;
        double widest = labels.Take(n).Max(t => Text(t, ChartPaint.Label).Width) + 10;
        double apart = n < 2 ? double.MaxValue : Math.Abs(XOf(1, count, plot) - XOf(0, count, plot));
        int every = apart >= widest ? 1 : (int)Math.Ceiling(widest / Math.Max(1, apart));
        for (int i = n - 1; i >= 0; i -= every)
        {
            if (labels[i].Length == 0) continue;
            var t = Text(labels[i], i == n - 1 ? ChartPaint.TextBrush : ChartPaint.Label);
            double x = Math.Clamp(XOf(i, count, plot) - t.Width / 2, plot.Left - 4, ActualWidth - t.Width);
            dc.DrawText(t, new Point(x, plot.Bottom + 5));
        }
    }

    /// <summary>A bar a day; a day not recorded is a flat grey line along the foot, the bar under the pointer full and the rest a touch lighter.</summary>
    private void DrawBars(DrawingContext dc, IReadOnlyList<double?> values, Brush brush, double floor, Func<double, double> yOf, Rect plot)
    {
        double slot = plot.Width / values.Count;
        double gap = Math.Min(8, slot * 0.2), width = Math.Max(1, slot - gap);
        var missing = new Pen(ChartPaint.Faint, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        missing.Freeze();
        for (int i = 0; i < values.Count; i++)
        {
            double left = plot.Left + i * slot + gap / 2;
            if (values[i] is not { } v)
            {
                dc.DrawLine(missing, new Point(left + 1, floor - 1), new Point(left + width - 1, floor - 1));
                continue;
            }
            if (v <= 0) continue;
            double y = Math.Min(yOf(v), floor - 2); // the least bar still shows
            if (i != _hover && _hover >= 0) dc.PushOpacity(0.7);
            dc.DrawRoundedRectangle(brush, null, new Rect(left, y, width, floor - y), 3, 3);
            if (i != _hover && _hover >= 0) dc.Pop();
        }
    }
}
