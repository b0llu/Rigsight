using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Converters;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>A point of a reading's line, its value in the unit shown.</summary>
/// <param name="At">Where it is along the chart (Unix seconds, or the middle of its slot: 0.5, 1.5…).</param>
/// <param name="Soft">No game was in front: drawn faded.</param>
/// <param name="Hollow">Today's, or one with little on record: its dot isn't filled.</param>
/// <param name="Old">An older part's, or from before a fan's setting changed: drawn grey.</param>
public readonly record struct ReadingPoint(double At, double Value, bool Soft = false, bool Hollow = false, bool Old = false);

/// <summary>A reading's line: its theme brush by name and its points, in order. <paramref name="Soft"/>: all of it without a game in front.</summary>
public sealed record ChartReading(string Ink, IReadOnlyList<ReadingPoint> Points, double Width = 2, bool Soft = false);

/// <summary>A stretch the pointer lights as a whole (an hour, a day, a week, a month), its hover, and what a click on it opens.</summary>
public sealed record ReadingSlot(double From, double To, Func<RichTip> Tip, Action? Open = null);

/// <summary>A label under the chart.</summary>
public sealed record ReadingTick(double At, string Text, bool Bright = false);

/// <summary>
/// A mark over the chart at the start of a stretch: a driver update (a dashed line with its diamond and version) or a new
/// part (a solid line with its name in a pill). A label that doesn't fit takes its short form, or none; the line stays.
/// </summary>
/// <param name="Click">What a click on it does (a driver: its versions); null: nothing, and no hand.</param>
public sealed record ReadingMark(double At, bool NewPart, string Label, string ShortLabel, Func<RichTip> Tip, Action? Click);

/// <summary>A chart's scale: its foot and top, how far apart its lines are, and a tick's words.</summary>
public sealed record ReadingScale(double Low, double High, double Step, Func<double, string> Word)
{
    /// <summary>Temperatures (in the unit shown): whole tens from the lowest to the highest, at least 30 tall, every 20 where it's more than 60.</summary>
    public static ReadingScale Temperatures(IEnumerable<double> values)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (double v in values) (lo, hi) = (Math.Min(lo, v), Math.Max(hi, v));
        if (lo > hi) (lo, hi) = (30, 90);
        lo = Math.Floor(lo / 10) * 10;
        hi = Math.Ceiling(hi / 10) * 10;
        if (hi - lo < 30)
        {
            lo = Math.Floor(((hi + lo) / 2 - 15) / 10) * 10;
            hi = lo + 30;
        }
        return new(lo, hi, hi - lo > 60 ? 20 : 10, v => $"{v:0}°");
    }

    /// <summary>From 0 to a round top over the highest, in four steps.</summary>
    public static ReadingScale FromZero(IEnumerable<double> values, Func<double, string> word)
    {
        double top = PowerChart.NiceTop(values.DefaultIfEmpty(0).Max());
        return new(0, top, top / 4, word);
    }
}

/// <summary>What a <see cref="ReadingChart"/> draws.</summary>
public sealed class ReadingData
{
    public required IReadOnlyList<ChartReading> Lines { get; init; }
    /// <summary>The chart's ends along its points.</summary>
    public required double From { get; init; }
    public required double To { get; init; }
    /// <summary>The furthest two points may be apart and still be joined: past it there's a gap.</summary>
    public required double Gap { get; init; }
    public required ReadingScale Scale { get; init; }
    public IReadOnlyList<ReadingTick> Ticks { get; init; } = [];
    /// <summary>The stretches the pointer lights; none: it goes from point to point.</summary>
    public IReadOnlyList<ReadingSlot> Slots { get; init; } = [];
    /// <summary>The hover at a point, where there are no slots.</summary>
    public Func<double, RichTip>? PointTip { get; init; }
    /// <summary>The hover in a gap, where there are no slots.</summary>
    public Func<double, RichTip>? GapTip { get; init; }
    /// <summary>Every point has its dot (a day's, a week's): there are few of them.</summary>
    public bool Dots { get; init; }
    /// <summary>Your usual, across the chart.</summary>
    public double? Usual { get; init; }
    /// <summary>
    /// A soft fill under each bright line (day charts, 2026-12-02: seven points across a wide card looked like bare threads).
    /// Unset: where there are no more than two bright lines (four lines' fills would muddy each other).
    /// </summary>
    public bool? Fill { get; init; }
    internal bool Fills => Fill ?? Lines.Count(l => !l.Soft) <= 2;
    /// <summary>Gentle curves between the points: only a day's points where they sit close together (a month), never minutes.</summary>
    internal bool Curves => Dots && (To - From) / Math.Max(1e-9, Gap) > 10;
    /// <summary>Where the PC went down on its own.</summary>
    public IReadOnlyList<double> Stops { get; init; } = [];
    public IReadOnlyList<ReadingMark> Marks { get; init; } = [];
    /// <summary>Said in the middle with no points.</summary>
    public string? Empty { get; init; }
    /// <summary>Which period it is: another one fades in, the same one read again just shows.</summary>
    public object? Key { get; init; }

    public IEnumerable<double> Values => Lines.SelectMany(l => l.Points).Select(p => p.Value);
}

/// <summary>
/// A reading over time (a temperature, a load, watts, a clock, a speed, the memory in use), drawn as a line at every range
/// on every page (one chart language, approved mock-up 2026-12-01): its average, highest or lowest, whichever the page's
/// switch says. A gap is where nothing was recorded, and the hover says so; a faded line had no game in front; a hollow
/// point is today's, or has little on record.
/// </summary>
public sealed class ReadingChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(ReadingData), typeof(ReadingChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((ReadingChart)d).Changed(e.OldValue as ReadingData, e.NewValue as ReadingData)));
    public ReadingData? Data { get => (ReadingData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public static readonly DependencyProperty PlotLeftProperty = DependencyProperty.Register(nameof(PlotLeft), typeof(double), typeof(ReadingChart),
        new FrameworkPropertyMetadata(52.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The room the scale takes (as wide as the chart's above it, where their columns line up).</summary>
    public double PlotLeft { get => (double)GetValue(PlotLeftProperty); set => SetValue(PlotLeftProperty, value); }

    public static readonly DependencyProperty LinkedProperty = DependencyProperty.Register(nameof(Linked), typeof(int), typeof(ReadingChart),
        new FrameworkPropertyMetadata(-1, (d, _) => ((ReadingChart)d).RedrawOver()));
    /// <summary>The slot the pointer is on in the chart above (its <see cref="DailyBars.Hovered"/>): lit here too, without a box. -1 for none.</summary>
    public int Linked { get => (int)GetValue(LinkedProperty); set => SetValue(LinkedProperty, value); }

    public static readonly DependencyProperty LinkedWordsProperty = DependencyProperty.Register(nameof(LinkedWords), typeof(Func<int, string>), typeof(ReadingChart));
    /// <summary>What's said at a slot lit from the chart above.</summary>
    public Func<int, string>? LinkedWords { get => (Func<int, string>?)GetValue(LinkedWordsProperty); set => SetValue(LinkedWordsProperty, value); }

    private static readonly DependencyPropertyKey HoveredPropertyKey = DependencyProperty.RegisterReadOnly(nameof(Hovered), typeof(int), typeof(ReadingChart), new PropertyMetadata(-1));
    public static readonly DependencyProperty HoveredProperty = HoveredPropertyKey.DependencyProperty;
    /// <summary>The slot under the pointer here, for the chart above to light (-1 for none).</summary>
    public int Hovered => (int)GetValue(HoveredProperty);
    public event Action? HoveredChanged;

    internal const double Right = 8, Foot = 24, Top = 8, MarkRow = 22, SoftOpacity = 0.62;

    /// <summary>How far a point's hover may rise above the chart: over its heading, inside its card.</summary>
    private const double RiseAbove = 60;

    private readonly ChartLayer _back, _lines, _front;
    private readonly RichPopup _popup;
    private readonly ChartTween _tween;
    private ReadingData? _old;

    /// <summary>How many times the lines were drawn (for tests): the pointer moving doesn't draw them again.</summary>
    internal int LinesDrawn { get; private set; }

    public ReadingChart()
    {
        _tween = new ChartTween(this);
        _back = new ChartLayer(DrawBack);
        _lines = new ChartLayer(dc => { LinesDrawn++; DrawLines(dc); });
        // The lines kept as a picture, as LineChart's: scrolling moves it, the hover layers either side are drawn on their own.
        KeptPicture.Keep(_lines);
        _front = new ChartLayer(DrawFront);
        AddVisualChild(_back);
        AddVisualChild(_lines);
        AddVisualChild(_front);
        _popup = new RichPopup(this);
        IsVisibleChanged += (_, _) => { if (!IsVisible) PointTo(null); };
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index == 0 ? _back : index == 1 ? _lines : _front;

    protected override Size MeasureOverride(Size available)
    {
        foreach (var layer in new[] { _back, _lines, _front }) layer.Measure(available);
        return new Size();
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var layer in new[] { _back, _lines, _front }) layer.Arrange(new Rect(final));
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        _lines.InvalidateVisual();
        RedrawOver();
    }

    private void RedrawOver()
    {
        _back.InvalidateVisual();
        _front.InvalidateVisual();
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private void Changed(ReadingData? old, ReadingData? now)
    {
        _old = old;
        bool other = old is not null && now is not null && old.Key is not null && !Equals(old.Key, now.Key);
        _tween.Start(other ? ChartTween.Kind.Swap : ChartTween.Kind.None);
        // Read again under the pointer (the minute's refresh): its hover stays, with the new figures.
        if (_at is { } at && !other) PointTo(at);
        else PointTo(null);
    }

    // ── Where things are ──

    private double PlotTop(ReadingData d) => Top + (d.Marks.Count > 0 ? MarkRow : 0);

    private Rect Plot(ReadingData d) => new(PlotLeft, PlotTop(d), Math.Max(1, ActualWidth - PlotLeft - Right), Math.Max(1, ActualHeight - Foot - PlotTop(d)));

    private static double X(ReadingData d, Rect plot, double at) => plot.Left + plot.Width * (at - d.From) / Math.Max(1e-9, d.To - d.From);

    private static double Y(ReadingData d, Rect plot, double v) => plot.Bottom - plot.Height * (Math.Clamp(v, d.Scale.Low, d.Scale.High) - d.Scale.Low) / Math.Max(1e-9, d.Scale.High - d.Scale.Low);

    private bool TooSmall => ActualWidth < PlotLeft + 60 || ActualHeight < 70;

    // ── The lines ──

    private void DrawLines(DrawingContext dc)
    {
        _markHits.Clear();
        var d = _tween.ShowsOld && _old is { } was ? was : Data;
        if (d is null || TooSmall) return;
        var plot = Plot(d);
        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        grid.Freeze();
        for (double v = d.Scale.Low; v <= d.Scale.High + d.Scale.Step * 0.01; v += d.Scale.Step)
        {
            double y = Math.Round(Y(d, plot, v)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            ChartPaint.Text(dc, this, d.Scale.Word(v), new Point(plot.Left - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
        }
        DrawTicks(dc, d, plot);

        dc.PushOpacity(_tween.Opacity);
        if (d.Lines.All(l => l.Points.Count == 0))
        {
            if (d.Empty is { Length: > 0 } empty) ChartPaint.Text(dc, this, empty, new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2), 12, ChartPaint.Muted, ChartPaint.Align.Center);
        }
        else
        {
            if (d.Usual is double usual && usual >= d.Scale.Low && usual <= d.Scale.High) ChartPaint.UsualLine(dc, plot.Left, plot.Right, Y(d, plot, usual));
            foreach (double at in d.Stops)
            {
                if (at < d.From || at > d.To) continue;
                double x = Math.Round(X(d, plot, at)) + 0.5;
                var mark = new PathGeometry([new PathFigure(new Point(x - 5, plot.Bottom), [new LineSegment(new Point(x + 5, plot.Bottom), false), new LineSegment(new Point(x, plot.Bottom - 8), false)], true)]);
                mark.Freeze();
                dc.DrawGeometry(ChartPaint.Hot, null, mark);
            }
            foreach (var line in d.Lines) DrawLine(dc, d, plot, line);
        }
        DrawMarks(dc, d, plot);
        dc.Pop();
    }

    private void DrawTicks(DrawingContext dc, ReadingData d, Rect plot)
    {
        var ticks = d.Ticks.Where(t => t.Text.Length > 0 && X(d, plot, t.At) >= plot.Left - 1 && X(d, plot, t.At) <= plot.Right + 1).ToList();
        if (ticks.Count == 0) return;
        // Every k-th label from the last, k as small as lets them all fit: evenly spaced whatever the chart's width (a
        // label that didn't fit used to be dropped alone, leaving uneven gaps).
        double widest = ticks.Max(t => ChartPaint.Width(this, t.Text, 11, ChartPaint.Label)) + 10;
        double apart = ticks.Count < 2 ? double.MaxValue : ticks.Zip(ticks.Skip(1), (a, b) => X(d, plot, b.At) - X(d, plot, a.At)).Min();
        int every = apart >= widest ? 1 : (int)Math.Ceiling(widest / Math.Max(1, apart));
        for (int i = ticks.Count - 1; i >= 0; i -= every)
        {
            var tick = ticks[i];
            double x = X(d, plot, tick.At), w = ChartPaint.Width(this, tick.Text, 11, ChartPaint.Label);
            double left = Math.Clamp(x - w / 2, plot.Left - 12, Math.Max(plot.Left, ActualWidth - w));
            ChartPaint.Text(dc, this, tick.Text, new Point(left, ActualHeight - Foot / 2 + 2), 11, tick.Bright ? ChartPaint.TextBrush : ChartPaint.Label);
        }
    }


    /// <summary>The kinds of line: with a game in front, without one, an older part's.</summary>
    private enum Kind { Full, Soft, Old }

    private static Kind KindOf(ChartReading line, ReadingPoint p) => p.Old ? Kind.Old : line.Soft || p.Soft ? Kind.Soft : Kind.Full;

    private static Brush Ink(string key) => ResourceBrushConverter.Of(key) ?? ChartPaint.CpuBrush;

    private static Brush Faded(Brush brush, double opacity)
    {
        var copy = brush.CloneCurrentValue();
        copy.Opacity = opacity;
        copy.Freeze();
        return copy;
    }

    private static Brush BrushOf(ChartReading line, Kind kind) => kind switch { Kind.Old => Faded(ChartPaint.Muted, 0.6), Kind.Soft => Faded(Ink(line.Ink), SoftOpacity), _ => Ink(line.Ink) };

    private void DrawLine(DrawingContext dc, ReadingData d, Rect plot, ChartReading line)
    {
        var points = line.Points;
        if (points.Count == 0) return;
        Point At(ReadingPoint p) => new(X(d, plot, p.At), Y(d, plot, p.Value));
        bool Joined(int i) => i > 0 && points[i].At - points[i - 1].At <= d.Gap && points[i].Old == points[i - 1].Old;
        var at = points.Select(At).ToArray();
        double[]? slope = d.Curves ? Slopes(at, Joined) : null;
        void To(StreamGeometryContext g, int i)
        {
            if (slope is null) { g.LineTo(at[i], true, true); return; }
            double h = (at[i].X - at[i - 1].X) / 3;
            g.BezierTo(new Point(at[i - 1].X + h, at[i - 1].Y + slope[i - 1] * h), new Point(at[i].X - h, at[i].Y - slope[i] * h), at[i], true, true);
        }

        // The soft fill under a bright line, from its colour to nothing at the foot.
        if (d.Fills && !line.Soft && Ink(line.Ink) is SolidColorBrush { Color: var ink })
        {
            var area = new StreamGeometry();
            bool any = false;
            using (var g = area.Open())
                for (int i = 0; i < points.Count; i++)
                {
                    if (Joined(i) || !(i + 1 < points.Count && Joined(i + 1))) continue;
                    int end = i;
                    while (end + 1 < points.Count && Joined(end + 1)) end++;
                    g.BeginFigure(new Point(at[i].X, plot.Bottom), true, true);
                    g.LineTo(at[i], false, false);
                    for (int k = i + 1; k <= end; k++) To(g, k);
                    g.LineTo(new Point(at[end].X, plot.Bottom), false, false);
                    (any, i) = (true, end);
                }
            if (any)
            {
                area.Freeze();
                var fill = new LinearGradientBrush(Color.FromArgb(46, ink.R, ink.G, ink.B), Color.FromArgb(0, ink.R, ink.G, ink.B), new Point(0, plot.Top), new Point(0, plot.Bottom)) { MappingMode = BrushMappingMode.Absolute };
                fill.Freeze();
                dc.DrawGeometry(fill, null, area);
            }
        }

        // A stretch takes the kind of the point it goes to: the line turns bright as the game comes to the front.
        foreach (var kind in new[] { Kind.Old, Kind.Soft, Kind.Full })
        {
            var geometry = new StreamGeometry();
            bool any = false;
            using (var g = geometry.Open())
            {
                bool open = false;
                for (int i = 1; i < points.Count; i++)
                {
                    if (!Joined(i) || KindOf(line, points[i]) != kind) { open = false; continue; }
                    if (!open) g.BeginFigure(at[i - 1], false, false);
                    To(g, i);
                    (open, any) = (true, true);
                }
            }
            if (!any) continue;
            geometry.Freeze();
            var pen = new Pen(BrushOf(line, kind), line.Width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        // A day's dots where there's room between them; one that stands alone always has its own.
        double room = plot.Width * d.Gap / Math.Max(1e-9, d.To - d.From);
        bool dots = d.Dots && room >= 12;
        for (int i = 0; i < points.Count; i++)
        {
            bool alone = !Joined(i) && !(i + 1 < points.Count && Joined(i + 1));
            if (!dots && !alone && !(d.Dots && points[i].Hollow)) continue;
            var brush = BrushOf(line, KindOf(line, points[i]));
            if (points[i].Hollow)
            {
                var edge = new Pen(brush, 1.5);
                edge.Freeze();
                dc.DrawEllipse(ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A)), edge, At(points[i]), 3.5, 3.5);
            }
            else if (dots)
            {
                dc.DrawEllipse(ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A)), null, At(points[i]), 4.6, 4.6);
                dc.DrawEllipse(brush, null, At(points[i]), 3.4, 3.4);
            }
            else dc.DrawEllipse(brush, null, At(points[i]), 2.2, 2.2);
        }
    }

    /// <summary>
    /// Each point's slope for a gentle curve through its joined neighbours that never swings past them (Fritsch and
    /// Carlson): a flat point where the line turns, so no day looks hotter or cooler than it was.
    /// </summary>
    internal static double[] Slopes(Point[] p, Func<int, bool> joined)
    {
        int n = p.Length;
        var t = new double[n];
        for (int a = 0; a < n;)
        {
            int b = a;
            while (b + 1 < n && joined(b + 1)) b++;
            if (b > a)
            {
                var m = new double[b - a];
                for (int i = a; i < b; i++) m[i - a] = (p[i + 1].Y - p[i].Y) / Math.Max(1e-9, p[i + 1].X - p[i].X);
                t[a] = m[0];
                t[b] = m[^1];
                for (int i = a + 1; i < b; i++) t[i] = m[i - a - 1] * m[i - a] <= 0 ? 0 : (m[i - a - 1] + m[i - a]) / 2;
                for (int i = a; i < b; i++)
                {
                    double k = m[i - a];
                    if (k == 0) { t[i] = t[i + 1] = 0; continue; }
                    double x = t[i] / k, y = t[i + 1] / k, sq = x * x + y * y;
                    if (sq > 9) { double f = 3 / Math.Sqrt(sq); t[i] = f * x * k; t[i + 1] = f * y * k; }
                }
            }
            a = b + 1;
        }
        return t;
    }

    // ── Driver updates and new parts ──

    private readonly List<(Rect Hit, int Index)> _markHits = [];

    private int MarkAt(Point p)
    {
        // The last drawn first: a new part's line is drawn over a driver's.
        for (int k = _markHits.Count - 1; k >= 0; k--) if (_markHits[k].Hit.Contains(p)) return _markHits[k].Index;
        return -1;
    }

    /// <summary>
    /// A new part's solid line with its name in a filled pill over it, then each driver's dashed line with its diamond and
    /// version. The new parts' names go first (they say what everything before them is); a driver's takes its short form
    /// where the long one would run into another, or none.
    /// </summary>
    private void DrawMarks(DrawingContext dc, ReadingData d, Rect plot)
    {
        if (d.Marks.Count == 0) return;
        double rowMid = plot.Top - MarkRow / 2 - 3, lineTop = plot.Top - 8;
        var taken = new List<(double L, double R)>();
        bool Free(double l, double r) => l >= 0 && r <= ActualWidth && taken.All(t => r + 6 <= t.L || l >= t.R + 6);
        double Place(ReadingMark m) => Math.Round(X(d, plot, m.At)) + 0.5;
        var ink = Ink(d.Lines.Count > 0 ? d.Lines[0].Ink : "CpuBrush");

        var dashed = new Pen(ChartPaint.Brush(ChartPaint.Res("MutedColor", 0xA3), 0.8), 1) { DashStyle = new DashStyle([3, 3], 0) };
        dashed.Freeze();
        var solid = new Pen(ink, 2);
        solid.Freeze();
        var marks = d.Marks.Select((m, i) => (Mark: m, Index: i)).Where(m => m.Mark.At >= d.From && m.Mark.At <= d.To).ToList();
        foreach (var (m, _) in marks.Where(m => !m.Mark.NewPart))
        {
            double x = Place(m);
            dc.DrawLine(dashed, new Point(x, lineTop), new Point(x, plot.Bottom));
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(x, rowMid - 4.5), true, true);
                g.LineTo(new Point(x + 4.5, rowMid), true, false);
                g.LineTo(new Point(x, rowMid + 4.5), true, false);
                g.LineTo(new Point(x - 4.5, rowMid), true, false);
            }
            diamond.Freeze();
            dc.DrawGeometry(ChartPaint.FpsMarkText, null, diamond);
        }
        foreach (var (m, _) in marks.Where(m => m.Mark.NewPart))
        {
            dc.DrawLine(solid, new Point(Place(m), lineTop), new Point(Place(m), plot.Bottom + 3));
            dc.DrawEllipse(ink, null, new Point(Place(m), plot.Bottom + 3), 4, 4);
        }

        foreach (var (m, index) in marks.Where(m => m.Mark.NewPart).Concat(marks.Where(m => !m.Mark.NewPart)).ToList())
        {
            double x = Place(m);
            var hit = new Rect(x - 6, lineTop, 12, plot.Bottom - lineTop);
            if (m.NewPart)
            {
                var on = OnBrush(ink);
                foreach (var text in new[] { ChartPaint.Format(this, m.Label, 12, on, bold: true), ChartPaint.Format(this, m.ShortLabel, 12, on, bold: true) })
                {
                    double w = text.Width + 24, left = Math.Clamp(x - w / 2, 0, Math.Max(0, ActualWidth - w));
                    if (!Free(left, left + w)) continue;
                    taken.Add((left, left + w));
                    var pill = new Rect(left, rowMid - 12, w, 22);
                    dc.DrawRoundedRectangle(ink, null, pill, 11, 11);
                    dc.DrawText(text, new Point(left + 12, pill.Top + (pill.Height - text.Height) / 2));
                    hit.Union(pill);
                    break;
                }
            }
            else
            {
                hit.Union(new Rect(x - 8, rowMid - 9, 16, 18));
                foreach (var text in new[] { ChartPaint.Format(this, m.Label, 10.5, ChartPaint.FpsMarkText), ChartPaint.Format(this, m.ShortLabel, 10.5, ChartPaint.FpsMarkText) })
                {
                    if (!Free(x + 8, x + 8 + text.Width)) continue;
                    taken.Add((x + 8, x + 8 + text.Width));
                    dc.DrawText(text, new Point(x + 8, rowMid - text.Height / 2));
                    hit.Union(new Rect(x - 8, rowMid - 9, 16 + text.Width + 4, 18));
                    break;
                }
            }
            _markHits.Add((hit, index));
        }
    }

    /// <summary>Black or white, whichever reads on the part's colour (a light theme's is darker).</summary>
    private static Brush OnBrush(Brush brush) => brush is SolidColorBrush { Color: var c } && (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) < 140 ? Brushes.White : Brushes.Black;

    // ── The pointer ──

    private Point? _at;
    private int _mark = -1;
    // The hover shown, made once while the pointer stays on the same thing.
    private (ReadingData? Data, int Kind, double At) _tipOf;
    private RichTip? _tip;

    /// <summary>What the hover box opens beside (for tests): never where the pointer is, or the box takes it and flickers.</summary>
    internal Rect? TipBeside { get; private set; }

    protected override void OnMouseMove(MouseEventArgs e) => PointTo(e.GetPosition(this));
    protected override void OnMouseLeave(MouseEventArgs e) => PointTo(null);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Open(e.GetPosition(this))) e.Handled = true;
    }

    /// <summary>A click at a place: a driver's versions, or the day there. False: nothing to open.</summary>
    internal bool Open(Point at)
    {
        if (Data is not { } d) return false;
        var open = MarkAt(at) is var m and >= 0 ? d.Marks[m].Click : SlotAt(d, at) is var s and >= 0 ? d.Slots[s].Open : null;
        open?.Invoke();
        return open is not null;
    }

    internal int SlotAt(ReadingData d, Point p)
    {
        var plot = Plot(d);
        if (p.X < plot.Left || p.X > plot.Right) return -1;
        double at = d.From + (p.X - plot.Left) / plot.Width * (d.To - d.From);
        for (int i = 0; i < d.Slots.Count; i++) if (at >= d.Slots[i].From && at < d.Slots[i].To) return i;
        return -1;
    }

    private double? PointNear(ReadingData d, Point p)
    {
        var plot = Plot(d);
        if (p.X < plot.Left || p.X > plot.Right) return null;
        double at = d.From + (p.X - plot.Left) / plot.Width * (d.To - d.From), best = double.NaN;
        foreach (var line in d.Lines)
        {
            int lo = 0, hi = line.Points.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (line.Points[mid].At < at) lo = mid + 1; else hi = mid; }
            foreach (int i in new[] { lo - 1, lo })
                if (i >= 0 && i < line.Points.Count && (double.IsNaN(best) || Math.Abs(line.Points[i].At - at) < Math.Abs(best - at))) best = line.Points[i].At;
        }
        return double.IsNaN(best) ? null : best;
    }

    /// <summary>The pointer at a place (null: gone): what's there lights and says what it is.</summary>
    internal void PointTo(Point? at)
    {
        _at = at;
        var d = Data;
        int slot = -1;
        _mark = -1;
        Rect? beside = null;
        if (d is not null && at is { } p && !TooSmall)
        {
            var plot = Plot(d);
            _mark = MarkAt(p);
            if (_mark >= 0)
            {
                Tip(d, 1, _mark, d.Marks[_mark].Tip);
                var near = _markHits.First(h => h.Index == _mark).Hit;
                beside = new Rect(near.Left, plot.Top, near.Width, plot.Height);
            }
            else if (d.Slots.Count > 0)
            {
                slot = SlotAt(d, p);
                if (slot >= 0)
                {
                    Tip(d, 2, slot, d.Slots[slot].Tip);
                    // Beside the whole slot, not just its guide: the box is a window of its own, and opened under the
                    // pointer (a wide hour, pointed right of its middle) it took the pointer, closed, and opened again,
                    // flickering (the user, 2026-12-02).
                    double gx = SlotX(d, plot, slot);
                    double left = Math.Max(plot.Left, Math.Min(gx - 2, X(d, plot, d.Slots[slot].From)));
                    double right = Math.Min(plot.Right, Math.Max(gx + 2, X(d, plot, d.Slots[slot].To)));
                    beside = new Rect(left, plot.Top, Math.Max(4, right - left), plot.Height);
                }
            }
        }
        Cursor = d is not null && (_mark >= 0 && d.Marks[_mark].Click is not null || slot >= 0 && d.Slots[slot].Open is not null) ? Cursors.Hand : null;
        if (slot != Hovered)
        {
            SetValue(HoveredPropertyKey, slot);
            HoveredChanged?.Invoke();
        }
        TipBeside = beside;
        if (beside is { } column && _tip is { } tip) _popup.Show(tip, column);
        else _popup.Hide();
        RedrawOver();
    }

    private void Tip(ReadingData d, int kind, double at, Func<RichTip> make)
    {
        if (_tip is not null && ReferenceEquals(_tipOf.Data, d) && _tipOf.Kind == kind && _tipOf.At == at) return;
        _tip = make();
        _tipOf = (d, kind, at);
    }

    /// <summary>The slot pointed at (here or in the chart above), lit behind the lines; or the line at the point.</summary>
    private void DrawBack(DrawingContext dc)
    {
        if (Data is not { } d || TooSmall) return;
        var plot = Plot(d);
        int slot = Hovered >= 0 ? Hovered : Linked;
        if (slot >= 0 && slot < d.Slots.Count)
        {
            // A line's hover is a thin guide with a dot on each line (2026-12-02); the lit column is for bars.
            double x = Math.Round(SlotX(d, plot, slot)) + 0.5;
            var guide = new Pen(ChartPaint.Cursor, 1);
            guide.Freeze();
            dc.DrawLine(guide, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        else if (_mark < 0 && d.Slots.Count == 0 && _at is { } at && at.X >= plot.Left && at.X <= plot.Right)
        {
            double x = Math.Round(PointNear(d, at) is double near && Math.Abs(X(d, plot, near) - at.X) <= Reach(d, plot) ? X(d, plot, near) : at.X) + 0.5;
            var guide = new Pen(ChartPaint.Cursor, 1);
            guide.Freeze();
            dc.DrawLine(guide, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
    }

    /// <summary>Where a slot's guide stands: on its point (a day's), else in its middle.</summary>
    private static double SlotX(ReadingData d, Rect plot, int slot)
    {
        var s = d.Slots[slot];
        double mid = (s.From + s.To) / 2;
        return X(d, plot, SlotPoint(d, s) ?? mid);
    }

    /// <summary>The point of a slot nearest its middle, on any line.</summary>
    private static double? SlotPoint(ReadingData d, ReadingSlot s)
    {
        double mid = (s.From + s.To) / 2;
        double? best = null;
        foreach (var line in d.Lines)
            foreach (var p in line.Points)
                if (p.At >= s.From && p.At < s.To && (best is not double b || Math.Abs(p.At - mid) < Math.Abs(b - mid))) best = p.At;
        return best;
    }

    private static double Reach(ReadingData d, Rect plot) => Math.Max(3, plot.Width * d.Gap / Math.Max(1e-9, d.To - d.From));

    private void DrawFront(DrawingContext dc)
    {
        if (Data is not { } d || TooSmall) return;
        var plot = Plot(d);
        if (Hovered < 0 && Linked >= 0 && Linked < d.Slots.Count && LinkedWords?.Invoke(Linked) is { Length: > 0 } said)
        {
            var s = d.Slots[Linked];
            DailyBars.DrawTag(dc, this, said, (X(d, plot, s.From) + X(d, plot, s.To)) / 2, 0, ActualWidth);
        }
        int lit = Hovered >= 0 ? Hovered : Linked;
        if (_mark < 0 && lit >= 0 && lit < d.Slots.Count && SlotPoint(d, d.Slots[lit]) is double here)
        {
            double sx = X(d, plot, here);
            foreach (var line in d.Lines)
                foreach (var p in line.Points)
                {
                    if (p.At != here) continue;
                    dc.DrawEllipse(ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A)), null, new Point(sx, Y(d, plot, p.Value)), 6, 6);
                    dc.DrawEllipse(BrushOf(line, KindOf(line, p)), null, new Point(sx, Y(d, plot, p.Value)), 4, 4);
                    break;
                }
        }
        if (_mark >= 0 || d.Slots.Count > 0 || _at is not { } at || at.X < plot.Left || at.X > plot.Right) return;
        RichTip? tip;
        double gx = at.X;
        if (PointNear(d, at) is double near && Math.Abs(X(d, plot, near) - at.X) <= Reach(d, plot))
        {
            gx = X(d, plot, near);
            foreach (var line in d.Lines)
                foreach (var p in line.Points)
                {
                    if (p.At != near) continue;
                    dc.DrawEllipse(ChartPaint.Brush(ChartPaint.Res("SurfaceColor", 0x0A)), null, new Point(gx, Y(d, plot, p.Value)), 6, 6);
                    dc.DrawEllipse(BrushOf(line, KindOf(line, p)), null, new Point(gx, Y(d, plot, p.Value)), 4, 4);
                    break;
                }
            if (d.PointTip is { } make) Tip(d, 3, near, () => make(near));
            tip = d.PointTip is null ? null : _tip;
        }
        else
        {
            double t = d.From + (at.X - plot.Left) / plot.Width * (d.To - d.From);
            tip = d.GapTip?.Invoke(t);
        }
        if (tip is not null) RichHover.Draw(dc, this, tip, new Rect(gx, plot.Top, 0, plot.Height), new Rect(0, -RiseAbove, ActualWidth, ActualHeight + RiseAbove));
    }

    // ── The labels under it ──

    /// <summary>The clock along a day or two ("9 AM" every few hours), an hour in the middle of its own.</summary>
    internal static List<ReadingTick> HourTicks(DateTime from, DateTime to, Func<DateTime, double> at)
    {
        double hours = (to - from).TotalHours;
        int every = hours <= 8 ? 1 : hours <= 14 ? 2 : hours <= 26 ? 3 : hours <= 50 ? 6 : 12;
        var ticks = new List<ReadingTick>();
        for (var h = from.Date.AddHours(from.Hour); h < to; h = h.AddHours(1))
            if (h.Hour % every == 0)
                ticks.Add(new(at(h), hours > 26 && h.Hour == 0 ? h.ToString("ddd d", CultureInfo.CurrentCulture) : TimeText.At(h, "h tt")));
        return ticks;
    }

    /// <summary>A slot's label: "Mon 3" up to a week of days, "3 Nov" after that, a month's name.</summary>
    internal static string DayWord(DateTime day, int count) => day.ToString(count <= 7 ? "ddd d" : "d MMM", CultureInfo.CurrentCulture);

    /// <summary>A label for every day: the chart shows as many as it has room for, the last one always among them.</summary>
    internal static List<ReadingTick> DayTicks(IReadOnlyList<DateTime> days) =>
        [.. days.Select((day, i) => new ReadingTick(i + 0.5, DayWord(day, days.Count), day.Date == DateTime.Today))];

    /// <summary>The labels of weeks: each one's first day while there are few, then the months.</summary>
    internal static List<ReadingTick> WeekTicks(IReadOnlyList<DateTime> starts) =>
        starts.Count <= 14 ? [.. starts.Select((s, i) => new ReadingTick(i + 0.5, s.ToString("d MMM", CultureInfo.CurrentCulture)))] : MonthTicks(starts);

    /// <summary>The labels of months (or of many weeks): a month's name where it begins, a year's in January.</summary>
    internal static List<ReadingTick> MonthTicks(IReadOnlyList<DateTime> starts)
    {
        var ticks = new List<ReadingTick>();
        for (int i = 0; i < starts.Count; i++)
            if (i == 0 || starts[i].Month != starts[i - 1].Month)
                ticks.Add(new(i + 0.5, starts[i].ToString(i > 0 && starts[i].Month == 1 ? "yyyy" : "MMM", CultureInfo.CurrentCulture)));
        return ticks;
    }
}
