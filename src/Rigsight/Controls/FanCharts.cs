using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>
/// What the fan charts share: theme brushes (as the other charts take them), a dashed rpm grid from 0, labels, and a
/// hover guide with a box of what's under the pointer.
/// </summary>
public abstract class FanChartBase : FrameworkElement
{
    protected const double AxisWidth = 44, AxisHeight = 22, Top = 8;

    /// <summary>The room a speed's scale takes, its unit on every line ("2,250 RPM").</summary>
    internal const double RpmWidth = 62;

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(
        nameof(Brush), typeof(Brush), typeof(FanChartBase), new FrameworkPropertyMetadata(Brushes.SeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(FanChartBase), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(FanChartBase), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(FanChartBase), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(FanChartBase), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected FanChartBase()
    {

        KeptPicture.Keep(this);
        SetResourceReference(GridBrushProperty, "StrokeBrush");
        SetResourceReference(LabelBrushProperty, "FaintBrush");
        SetResourceReference(MutedBrushProperty, "MutedBrush");
        SetResourceReference(LineBrushProperty, "TextBrush");
    }

    /// <summary>The fan's colour (its dots and bars).</summary>
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public Brush MutedBrush { get => (Brush)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    private static readonly Typeface Font = new("Segoe UI");

    /// <summary>A see-through copy of a brush (frozen: charts redraw often).</summary>
    protected static Brush Faded(Brush brush, double opacity)
    {
        var copy = brush.Clone();
        copy.Opacity = opacity;
        copy.Freeze();
        return copy;
    }

    protected FormattedText Text(string text, Brush brush, double size = 11) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected void Label(DrawingContext dc, string text, Point at, Brush brush, bool right = false, bool center = false)
    {
        var ft = Text(text, brush);
        dc.DrawText(ft, new Point(right ? at.X - ft.Width : center ? at.X - ft.Width / 2 : at.X, at.Y - ft.Height / 2));
    }

    /// <summary>A round top for the rpm axis (four steps of 250, 500, 750…), from 0.</summary>
    protected static double RpmTop(double max) =>
        new[] { 250.0, 500, 750, 1000, 1250, 1500, 2000, 2500 }.FirstOrDefault(s => s * 4 >= max * 1.05, 5000) * 4;

    // ── Hover ──

    /// <summary>Where the pointer is over the chart (null: not over it).</summary>
    protected internal double? HoverX { get; internal set; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        HoverX = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        HoverX = null;
        InvalidateVisual();
    }

    // The whole chart takes the pointer, not only its marks.
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private static Pen? _guide;

    /// <summary>A guide line at <paramref name="x"/> and, beside it (flipping near the right edge), a box: a title and lines.</summary>
    protected void Hover(DrawingContext dc, Rect plot, double x, string title, IReadOnlyList<string> lines)
    {
        if (_guide?.Brush != ChartPaint.Cursor)
        {
            _guide = new Pen(ChartPaint.Cursor, 1);
            _guide.Freeze();
        }
        dc.DrawLine(_guide, new Point(Math.Round(x) + 0.5, plot.Top), new Point(Math.Round(x) + 0.5, plot.Bottom));
        var head = Text(title, ChartPaint.TextBrush, 12);
        var rows = lines.Select(l => Text(l, ChartPaint.Muted, 12)).ToList();
        const double pad = 10, lineH = 18;
        double w = Math.Max(head.Width, rows.Select(r => r.Width).DefaultIfEmpty(0).Max()) + pad * 2;
        double h = pad * 2 + head.Height + 2 + rows.Count * lineH;
        double left = x + 14 + w > plot.Right ? x - 14 - w : x + 14;
        var box = new Rect(Math.Max(plot.Left, left), plot.Top + 4, w, h);
        dc.DrawRoundedRectangle(ChartPaint.TooltipBg, ChartPaint.TooltipBorder, box, 8, 8);
        dc.DrawText(head, new Point(box.Left + pad, box.Top + pad));
        double y = box.Top + pad + head.Height + 2;
        foreach (var r in rows)
        {
            dc.DrawText(r, new Point(box.Left + pad, y + (lineH - r.Height) / 2));
            y += lineH;
        }
    }

    /// <summary>The plot area, with the rpm grid and its labels drawn.</summary>
    /// <param name="bottom">The scale's foot (0 but for a set speed's narrow band), and how many <paramref name="rows"/> it's ruled in.</param>
    protected Rect Plot(DrawingContext dc, double top, double bottom = 0, int rows = 4)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var plot = new Rect(RpmWidth, Top, Math.Max(1, ActualWidth - RpmWidth - 6), Math.Max(1, ActualHeight - AxisHeight - Top));
        var pen = new Pen(GridBrush, 1) { DashStyle = new DashStyle([3, 4], 0) };
        pen.Freeze();
        for (int i = 0; i <= rows; i++)
        {
            double y = Math.Round(plot.Bottom - plot.Height * i / rows) + 0.5;
            dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
            Label(dc, bottom + (top - bottom) * i / rows is var v and > 0 ? $"{v.ToString("N0", CultureInfo.CurrentCulture)} RPM" : "0", new Point(plot.Left - 8, y), LabelBrush, right: true);
        }
        return plot;
    }
}

/// <summary>A few minutes at much the same temperature and speed, drawn as one dot (stronger the more minutes).</summary>
public sealed record FanDot(double Temp, double Rpm, int Minutes);

/// <summary>A fan's minutes at one degree: its typical speed while turning, and how often it stood still there (null: not kept, a year's days).</summary>
public sealed record FanTempBin(int Temp, double Rpm, int Minutes, double? StillShare);

/// <summary>
/// A fan's speed at each temperature of the chip it follows: its minutes as dots (the last days), its usual curve under
/// load as a line, and the range where it stands still (a card's zero-rpm mode) shaded. Hover a temperature for the
/// typical speed there and how many minutes say so. A fan on a curve shows a rising band; one at a set speed, a flat one.
/// </summary>
public sealed class FanCurveChart : FanChartBase
{
    public static readonly DependencyProperty DotsProperty = DependencyProperty.Register(
        nameof(Dots), typeof(IReadOnlyList<FanDot>), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BinsProperty = DependencyProperty.Register(
        nameof(Bins), typeof(IReadOnlyList<FanTempBin>), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(IReadOnlyList<Point>), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineLabelProperty = DependencyProperty.Register(
        nameof(LineLabel), typeof(string), typeof(FanCurveChart), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SilentBelowProperty = DependencyProperty.Register(
        nameof(SilentBelow), typeof(double?), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The minutes, gathered into dots (temperature in °C, rpm).</summary>
    public IReadOnlyList<FanDot>? Dots { get => (IReadOnlyList<FanDot>?)GetValue(DotsProperty); set => SetValue(DotsProperty, value); }
    /// <summary>Each degree's typical speed, for the hover.</summary>
    public IReadOnlyList<FanTempBin>? Bins { get => (IReadOnlyList<FanTempBin>?)GetValue(BinsProperty); set => SetValue(BinsProperty, value); }
    /// <summary>The usual speed at each temperature, as a line.</summary>
    public IReadOnlyList<Point>? Line { get => (IReadOnlyList<Point>?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public string LineLabel { get => (string)GetValue(LineLabelProperty); set => SetValue(LineLabelProperty, value); }
    /// <summary>Stands still below this temperature (°C); null when it never does.</summary>
    public double? SilentBelow { get => (double?)GetValue(SilentBelowProperty); set => SetValue(SilentBelowProperty, value); }
    public static readonly DependencyProperty WaitTextProperty = DependencyProperty.Register(
        nameof(WaitText), typeof(string), typeof(FanCurveChart), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SubProperty = DependencyProperty.Register(
        nameof(Sub), typeof(string), typeof(FanCurveChart), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FasterProperty = DependencyProperty.Register(
        nameof(Faster), typeof(Core.Reports.FasterStretch), typeof(FanCurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SteadyProperty = DependencyProperty.Register(
        nameof(Steady), typeof(bool), typeof(FanCurveChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FasterBrushProperty = DependencyProperty.Register(
        nameof(FasterBrush), typeof(Brush), typeof(FanCurveChart), new FrameworkPropertyMetadata(Brushes.CornflowerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public FanCurveChart() => SetResourceReference(FasterBrushProperty, "CpuBrush");

    /// <summary>In the middle of the chart before the chip has warmed ("The curve fills in once the GPU warms past 50°.", 1.24).</summary>
    public string WaitText { get => (string)GetValue(WaitTextProperty); set => SetValue(WaitTextProperty, value); }
    /// <summary>The hover's grey line ("GPU temperature, today").</summary>
    public string Sub { get => (string)GetValue(SubProperty); set => SetValue(SubProperty, value); }
    /// <summary>Where it ran faster than its usual curve, marked in blue (an observation, never amber).</summary>
    public Core.Reports.FasterStretch? Faster { get => (Core.Reports.FasterStretch?)GetValue(FasterProperty); set => SetValue(FasterProperty, value); }
    /// <summary>A fan at a set speed: a narrow band round it.</summary>
    public bool Steady { get => (bool)GetValue(SteadyProperty); set => SetValue(SteadyProperty, value); }
    public Brush FasterBrush { get => (Brush)GetValue(FasterBrushProperty); set => SetValue(FasterBrushProperty, value); }

    /// <summary>What the chart says with no minutes ("Nothing measured yet today", or "Not recorded" for a period that's over).</summary>
    public string? EmptyText { get => (string?)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < RpmWidth + 40 || ActualHeight < AxisHeight + 40) return;
        var dots = Dots ?? [];
        var line = Line ?? [];
        if (dots.Count == 0 && line.Count == 0)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            Label(dc, EmptyText ?? Wording.NotRecorded, new Point(ActualWidth / 2, ActualHeight / 2), LabelBrush, center: true);
            return;
        }
        // Both axes fit what was measured (1.24): the heat it saw, the speeds it ran at, and the usual curve only where that
        // heat reaches it. With no dots (a year's curve alone) the line sets them.
        var temps = dots.Count > 0 ? dots.Select(d => d.Temp).ToList() : line.Select(p => p.X).ToList();
        double lo = Math.Floor(temps.Min()) - 2, hi = Math.Ceiling(temps.Max()) + 2;
        if (hi - lo < 10) (lo, hi) = ((lo + hi) / 2 - 5, (lo + hi) / 2 + 5);
        var shown = Within(line, lo, hi);
        var speeds = dots.Select(d => d.Rpm).Concat(shown.Select(p => p.Y)).DefaultIfEmpty(0).ToList();
        double low = 0, top;
        int rows = 4;
        if (Steady && speeds.Min() > 0)
        {
            // A set speed: a narrow band round it, on round steps.
            double step = new[] { 100.0, 150, 200, 500, 1000 }.First(x => x * 3 >= speeds.Max() - speeds.Min() + 200);
            low = Math.Max(0, Math.Floor((speeds.Min() - 100) / 50) * 50);
            rows = (int)Math.Max(2, Math.Ceiling((speeds.Max() + 60 - low) / step));
            top = low + step * rows;
        }
        else top = speeds.Max() <= 0 ? 500 : RpmTop(speeds.Max());
        var plot = Plot(dc, top, low, rows);
        double X(double t) => plot.Left + plot.Width * (t - lo) / (hi - lo);
        double Y(double r) => plot.Bottom - plot.Height * (Math.Clamp(r, low, top) - low) / (top - low);

        // The degree under the pointer, its column lit behind the dots.
        FanTempBin? bin = null;
        Rect column = Rect.Empty;
        if (HoverX is double hx && hx >= plot.Left && hx <= plot.Right && Bins is { Count: > 0 } bins)
        {
            double t = lo + (hx - plot.Left) / plot.Width * (hi - lo);
            var near = bins.MinBy(b => Math.Abs(b.Temp + 0.5 - t))!;
            if (Math.Abs(near.Temp + 0.5 - t) <= 2)
            {
                bin = near;
                double left = Math.Max(plot.Left, X(near.Temp)), right = Math.Min(plot.Right, X(near.Temp + 1));
                column = new Rect(left, plot.Top, Math.Max(6, right - left), plot.Height);
                RichHover.Lit(dc, column);
            }
        }

        if (SilentBelow is double silent && silent > lo)
        {
            var zone = new Rect(plot.Left, plot.Top, Math.Max(0, Math.Min(X(silent), plot.Right) - plot.Left), plot.Height);
            dc.DrawRectangle(Faded(Brush, 0.06), null, zone);
            var name = Text(Lang.T($"silent below ~{Units.TempShort(silent)}"), Brush);
            if (name.Width + 8 <= zone.Width) dc.DrawText(name, new Point(zone.Left + (zone.Width - name.Width) / 2, plot.Top + 4));
        }
        if (Faster is { } faster && faster.To > lo && faster.From < hi)
        {
            double left = X(Math.Max(lo, faster.From)), right = X(Math.Min(hi, faster.To));
            dc.DrawRectangle(Faded(FasterBrush, 0.09), null, new Rect(left, plot.Top, Math.Max(1, right - left), plot.Height));
            var name = Text(Lang.T("Faster than usual"), FasterBrush);
            dc.DrawText(name, new Point(Math.Clamp((left + right - name.Width) / 2, plot.Left, Math.Max(plot.Left, plot.Right - name.Width)), plot.Top + 2));
        }
        double every = hi - lo <= 12 ? 2 : hi - lo <= 26 ? 5 : 10;
        for (double t = Math.Ceiling(lo / every) * every; t <= hi; t += every)
            Label(dc, Units.TempShort(t), new Point(Math.Min(X(t), plot.Right - 8), plot.Bottom + 12), LabelBrush, center: true);

        // Dots: stronger where more minutes fell (four shades, made once per render).
        int most = dots.Count == 0 ? 1 : dots.Max(d => d.Minutes);
        var shades = Enumerable.Range(1, 4).Select(i => Faded(Brush, 0.2 + 0.2 * i)).ToArray();
        foreach (var d in dots)
        {
            int shade = Math.Clamp((int)Math.Ceiling(4 * Math.Sqrt(d.Minutes / (double)most)) - 1, 0, 3);
            dc.DrawEllipse(shades[shade], null, new Point(X(d.Temp), Y(d.Rpm)), 2.6, 2.6);
        }

        if (shown.Count >= 2)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(X(shown[0].X), Y(shown[0].Y)), false, false);
                g.PolyLineTo([.. shown.Skip(1).Select(p => new Point(X(p.X), Y(p.Y)))], true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, new Pen(Faded(LineBrush, 0.6), 1.5) { DashStyle = new DashStyle([4, 3], 0) }, geometry);
            var end = shown[^1];
            var ft = Text(LineLabel, MutedBrush);
            // Over a set speed's dots, under a curve's (the dots of a faster stretch sit over it).
            double ly = Steady ? Y(speeds.Max()) - ft.Height - 6 : Math.Min(plot.Bottom - ft.Height, Y(end.Y) + 8);
            dc.DrawText(ft, new Point(Math.Clamp(X(end.X) - ft.Width, plot.Left, Math.Max(plot.Left, plot.Right - ft.Width)), Math.Max(plot.Top, ly)));
        }
        if (WaitText is { Length: > 0 } wait)
            Label(dc, wait, new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2 + 0.5), MutedBrush, center: true);

        if (bin is { } at)
        {
            double? usual = Steady ? null : Core.Reports.FanFaster.At([.. line.Select(p => (p.X, p.Y))], at.Temp + 0.5);
            bool still = at.StillShare is >= 0.5;
            if (!still) dc.DrawEllipse(LineBrush, new Pen(ChartPaint.TooltipBg, 2), new Point(X(at.Temp + 0.5), Y(at.Rpm)), 4, 4);
            // Its usual here, how long it sat at this heat and how much of that it stood still (2026-12-08, approved mock-up).
            var facts = new List<RichFact>();
            if (usual is double u) facts.Add(new(Lang.T("Your usual here"), Rpm(u)));
            else if (Steady && shown.Count > 0) facts.Add(new(Lang.T("At every temperature"), Rpm(shown[0].Y)));
            facts.Add(new(Lang.T($"Time at {Units.TempShort(at.Temp)}"), Units.Duration(at.Minutes * 60.0)));
            if (at.StillShare is double share)
                facts.Add(new(Lang.T("Stood still"), share <= 0 ? Lang.T("Never") : $"{Math.Max(1, Math.Round(share * 100)):0}%"));
            var tip = new RichTip(Lang.T($"At {Units.TempShort(at.Temp)}"))
            {
                Sub = Sub.Length > 0 ? Sub : null,
                Big = still ? Lang.T("Stood still") : Rpm(at.Rpm),
                BigWord = still ? "" : Lang.T("average at this heat"),
                Facts = facts,
                Foot = Faster is { } f && at.Temp >= f.From && at.Temp < f.To && usual is double was && at.Rpm > was
                    ? Lang.T($"{at.Rpm - was:N0} RPM faster than your usual at this heat") : null,
            };
            LastTip = tip;
            RichHover.Draw(dc, this, tip, column, new Rect(0, -RiseAbove, ActualWidth, ActualHeight + RiseAbove));
        }
    }

    /// <summary>The hover drawn last (for tests).</summary>
    internal RichTip? LastTip { get; private set; }

    // The hover may rise over the card's heading to fit beside a short chart.
    private const double RiseAbove = 60;

    private static string Rpm(double v) => $"{Math.Round(v):N0} RPM";

    /// <summary>The usual curve between two temperatures, its ends cut to them.</summary>
    internal static List<Point> Within(IReadOnlyList<Point> line, double lo, double hi)
    {
        var usual = line.Select(p => (p.X, p.Y)).ToList();
        var inside = line.Where(p => p.X >= lo && p.X <= hi).ToList();
        if (Core.Reports.FanFaster.At(usual, lo) is double a && (inside.Count == 0 || inside[0].X > lo)) inside.Insert(0, new Point(lo, a));
        if (Core.Reports.FanFaster.At(usual, hi) is double z && (inside.Count == 0 || inside[^1].X < hi)) inside.Add(new Point(hi, z));
        return inside;
    }
}

/// <summary>One day on the 30-day chart: its average speed and its fastest (null bars: nothing recorded that day).
/// A day under an earlier speed setting is drawn faint (the page's figures are of the setting since).</summary>
public sealed record FanDayBar(DateTime Day, double? Average, double? Fastest, bool Earlier = false);
