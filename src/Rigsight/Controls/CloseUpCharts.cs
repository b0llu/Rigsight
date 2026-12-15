using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.CloseUps;
using Stretch = Rigsight.Core.CloseUps.Stretch;

namespace Rigsight.Controls;

/// <summary>
/// The colours of a close-up's parts (issue #20, approved mock-up): the game working on the CPU in the CPU's blue, waiting
/// for the GPU in the GPU's cyan, its own other threads grey, a free core violet, the drive pink, a driver white, and not
/// known as grey stripes. From the palette, so every theme has its own.
/// </summary>
internal static class PartInk
{
    /// <summary>A part's theme brush name ("CpuBrush"); "hat" for Not known's stripes.</summary>
    public static string BrushKey(TimePart part) => part switch
    {
        TimePart.Cpu => "CpuBrush",
        TimePart.Gpu => "GpuBrush",
        TimePart.Game => "MutedBrush",
        TimePart.Core => "PurpleBrush",
        TimePart.Drive => "PinkBrush",
        TimePart.Driver => "TextBrush",
        _ => "hat",
    };

    public static Brush Of(TimePart part) => part == TimePart.NotKnown ? Hatch : Res(BrushKey(part));

    public static string Name(TimePart part) => part switch
    {
        TimePart.Cpu => Lang.T("Game working on the CPU"),
        TimePart.Gpu => Lang.T("Waiting for the GPU"),
        TimePart.Game => Lang.T("Waiting for other parts of the game"),
        TimePart.Core => Lang.T("Waiting for a free core"),
        TimePart.Drive => Lang.T("Reading from the drive"),
        TimePart.Driver => Lang.T("A driver on its core"),
        _ => Lang.T("Not known"),
    };

    public static Brush Res(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    private static Brush? _hatch;
    private static Color _hatchFor;

    /// <summary>Grey stripes leaning right, in the theme's faint text colour: nothing recorded says what this time was.</summary>
    public static Brush Hatch
    {
        get
        {
            var c = ChartPaint.Res("FaintColor", 0x8C);
            if (_hatch is not null && _hatchFor == c) return _hatch;
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x50, c.R, c.G, c.B)), null, new Rect(0, 0, 6, 6));
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B)), 1.5);
                dc.DrawLine(pen, new Point(-1, 7), new Point(7, -1));
                dc.DrawLine(pen, new Point(-4, 4), new Point(4, -4));
                dc.DrawLine(pen, new Point(2, 10), new Point(10, 2));
            }
            var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 6, 6), ViewportUnits = BrushMappingMode.Absolute, Stretch = System.Windows.Media.Stretch.None };
            brush.Freeze();
            _hatchFor = c;
            return _hatch = brush;
        }
    }

    public static string Ms(double ms) => ms >= 10 ? $"{ms:0} ms" : $"{ms:0.0} ms";

    /// <summary>A bar of parts in <paramref name="r"/>: each its share, 2 px apart, the two ends rounded.</summary>
    public static void Bar(DrawingContext dc, Rect r, IReadOnlyList<double> values)
    {
        double total = values.Sum();
        if (total <= 0 || r.Width <= 0) return;
        var shown = values.Select((x, i) => (x, i)).Where(t => t.x > 0).ToList();
        double gaps = Math.Max(0, shown.Count - 1) * 2, at = r.Left, radius = Math.Min(6, r.Height / 2);
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        foreach (var (x, i) in shown)
        {
            double w = Math.Max(3, (r.Width - gaps) * x / total);
            dc.DrawRectangle(Of((TimePart)i), null, new Rect(at, r.Top, Math.Max(0, Math.Min(w, r.Right - at)), r.Height));
            at += w + 2;
        }
        dc.Pop();
    }
}

/// <summary>A part's colour square, for a legend row (<see cref="Part"/>: a <see cref="TimePart"/> as an int).</summary>
public sealed class PartSwatch : FrameworkElement
{
    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(nameof(Part), typeof(int), typeof(PartSwatch),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Part { get => (int)GetValue(PartProperty); set => SetValue(PartProperty, value); }

    public PartSwatch()
    {
        Width = 10;
        Height = 10;
    }

    protected override void OnRender(DrawingContext dc) =>
        dc.DrawRoundedRectangle(PartInk.Of((TimePart)Part), null, new Rect(0, 0, ActualWidth, ActualHeight), 3, 3);
}

/// <summary>A close-up's split bar: each part's share of the extra time, side by side, the ends rounded.</summary>
public sealed class PartBar : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(PartBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Values is { Count: > 0 } v) PartInk.Bar(dc, new Rect(0, 0, ActualWidth, ActualHeight), v);
    }
}

/// <summary>A share as a thin bar on a track (0 to 1), in <see cref="Fill"/> or a part's colour.</summary>
public sealed class ShareTrack : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ShareTrack),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(ShareTrack),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(nameof(Part), typeof(int), typeof(ShareTrack),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    /// <summary>A <see cref="TimePart"/> as an int, its colour used when <see cref="Fill"/> isn't set (-1: none).</summary>
    public int Part { get => (int)GetValue(PartProperty); set => SetValue(PartProperty, value); }

    public ShareTrack() => Height = 6;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = h / 2;
        dc.DrawRoundedRectangle(PartInk.Res("HoverBrush"), null, new Rect(0, 0, w, h), r, r);
        var fill = Fill ?? (Part >= 0 ? ((TimePart)Part == TimePart.NotKnown ? PartInk.Res("FaintBrush") : PartInk.Of((TimePart)Part)) : PartInk.Res("CpuBrush"));
        double v = Math.Clamp(Value, 0, 1);
        if (v > 0) dc.DrawRoundedRectangle(fill, null, new Rect(0, 0, Math.Max(h, w * v), h), r, r);
    }
}

/// <summary>A slow frame as the chart draws it: when it ended (Unix ms), how long it took, its usual and its extra by part.</summary>
public sealed record SlowFrameDot(long AtMs, double Ms, double Usual, IReadOnlyList<double> Extra, string When);

/// <summary>
/// Every slow frame of a close-up (redesign mock-up 2026-12-10): the usual frame as a line along the recording, each slow
/// frame a column from it, stacked in its parts' colours, so the chart says where the time went before any click. The
/// opened one has a ring; under the pointer the others fade (no lit column, which ran into close neighbours). Hover: the
/// frame against its usual and its parts in the rich hover; a click opens it.
/// </summary>
public sealed class SlowFramesChart : FrameworkElement
{
    public static readonly DependencyProperty FramesProperty = DependencyProperty.Register(nameof(Frames), typeof(IReadOnlyList<SlowFrameDot>), typeof(SlowFramesChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(nameof(Selected), typeof(int), typeof(SlowFramesChart),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty StartMsProperty = DependencyProperty.Register(nameof(StartMs), typeof(long), typeof(SlowFramesChart),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EndMsProperty = DependencyProperty.Register(nameof(EndMs), typeof(long), typeof(SlowFramesChart),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UsualProperty = DependencyProperty.Register(nameof(Usual), typeof(double), typeof(SlowFramesChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<SlowFrameDot>? Frames { get => (IReadOnlyList<SlowFrameDot>?)GetValue(FramesProperty); set => SetValue(FramesProperty, value); }
    public int Selected { get => (int)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public long StartMs { get => (long)GetValue(StartMsProperty); set => SetValue(StartMsProperty, value); }
    public long EndMs { get => (long)GetValue(EndMsProperty); set => SetValue(EndMsProperty, value); }
    public double Usual { get => (double)GetValue(UsualProperty); set => SetValue(UsualProperty, value); }

    private const double AxisW = 46, AxisH = 22, TopPad = 10, ColumnW = 8;
    private int _hover = -1;

    public SlowFramesChart()
    {

        KeptPicture.Keep(this);
        Focusable = true;
        Cursor = Cursors.Arrow;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private Rect Plot => new(AxisW, TopPad, Math.Max(10, ActualWidth - AxisW - 8), Math.Max(10, ActualHeight - TopPad - AxisH));

    private double Top()
    {
        double max = Math.Max(Usual * 2, Frames?.Select(f => f.Ms).DefaultIfEmpty(0).Max() ?? 0);
        foreach (double step in new[] { 20.0, 40, 80, 120, 200, 400, 800, 1600, 2400 })
            if (step >= max * 1.08) return step;
        return Math.Ceiling(max / 500) * 500;
    }

    private double X(long ms, Rect plot) => EndMs > StartMs ? plot.Left + plot.Width * Math.Clamp((ms - StartMs) / (double)(EndMs - StartMs), 0, 1) : plot.Left;

    private int Near(Point p)
    {
        if (Frames is not { Count: > 0 } f) return -1;
        var plot = Plot;
        int best = -1;
        double bestD = 10;
        for (int i = 0; i < f.Count; i++)
        {
            double d = Math.Abs(X(f[i].AtMs, plot) - p.X);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = Near(e.GetPosition(this));
        if (h == _hover) return;
        _hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        int h = Near(e.GetPosition(this));
        if (h >= 0) Selected = h;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Frames is not { Count: > 0 } f) return;
        if (e.Key == Key.Right) { Selected = Math.Min(f.Count - 1, Selected + 1); e.Handled = true; }
        else if (e.Key == Key.Left) { Selected = Math.Max(0, Selected - 1); e.Handled = true; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var plot = Plot;
        double top = Top();
        double Y(double ms) => plot.Bottom - plot.Height * Math.Clamp(ms / top, 0, 1);
        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        for (int i = 0; i <= 4; i++)
        {
            double v = top * i / 4, y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            ChartPaint.Text(dc, this, i == 4 ? $"{v:0} ms" : $"{v:0}", new Point(plot.Left - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
        }
        if (EndMs > StartMs)
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(StartMs).LocalDateTime;
            var first = start.AddSeconds(60 - start.Second).AddMilliseconds(-start.Millisecond);
            for (var t = first; t <= DateTimeOffset.FromUnixTimeMilliseconds(EndMs).LocalDateTime; t = t.AddMinutes(1))
                ChartPaint.Text(dc, this, ChartZoom.Clock(t), new Point(X(new DateTimeOffset(t).ToUnixTimeMilliseconds(), plot), plot.Bottom + 12), 11, ChartPaint.Label, ChartPaint.Align.Center);
        }
        var usualInk = PartInk.Res("CpuBrush");
        double uy = Math.Round(Y(Usual)) + 0.5;
        dc.PushOpacity(0.55);
        dc.DrawLine(new Pen(usualInk, 1.4), new Point(plot.Left, uy), new Point(plot.Right, uy));
        dc.Pop();
        ChartPaint.Text(dc, this, Lang.T($"usual {PartInk.Ms(Usual)}"), new Point(plot.Right - 2, uy + 10), 11, usualInk, ChartPaint.Align.Right);
        if (Frames is not { Count: > 0 } frames) return;
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            double x = Math.Round(X(f.AtMs, plot)), y = Y(f.Usual);
            bool faded = _hover >= 0 && i != _hover;
            if (faded) dc.PushOpacity(0.3);
            for (int p = 0; p < f.Extra.Count; p++)
            {
                double v = f.Extra[p];
                if (v < 0.2) continue;
                double h = Y(0) - Y(v);
                y -= h;
                dc.DrawRoundedRectangle(PartInk.Of((TimePart)p), null, new Rect(x - ColumnW / 2, y, ColumnW, Math.Max(1, h - 0.6)), 1.5, 1.5);
            }
            if (i == Selected)
                dc.DrawRoundedRectangle(null, new Pen(ChartPaint.TextBrush, 1.5), new Rect(x - ColumnW / 2 - 3, y - 3, ColumnW + 6, Y(f.Usual) - y + 6), 4, 4);
            if (faded) dc.Pop();
        }
        if (_hover >= 0 && _hover < frames.Count)
        {
            var f = frames[_hover];
            double x = X(f.AtMs, plot);
            var parts = f.Extra.Select((v, i) => (v, i)).Where(t => t.v >= 0.2).OrderBy(t => t.i == (int)TimePart.NotKnown).ThenByDescending(t => t.v).Take(4).ToList();
            var tip = new RichTip(f.When)
            {
                Sub = Lang.T($"Slow frame {_hover + 1} of {frames.Count}"),
                Big = PartInk.Ms(f.Ms),
                BigWord = Lang.T($"against a usual {PartInk.Ms(f.Usual)}"),
                Split = [.. f.Extra.Select((v, i) => (PartInk.Of((TimePart)i), v)).Where(s => s.v > 0)],
                Rows = [.. parts.Select(p => new RichRow(PartInk.Of((TimePart)p.i), PartInk.Name((TimePart)p.i), PartInk.Ms(p.v)))],
                Foot = Lang.T("Click to open it"),
            };
            RichHover.Draw(dc, this, tip, new Rect(x - 8, plot.Top, 16, plot.Height), new Rect(0, 0, ActualWidth, ActualHeight + 200));
        }
    }
}

/// <summary>One lane of the window around a moment, as drawn: its name and its stretches.</summary>
public sealed record LaneRow(string Name, IReadOnlyList<Stretch> Stretches, LaneKind Kind);

/// <summary>
/// The 300 ms around a slow frame or a moment (redesign mock-up 2026-12-10): a lane each for the game's main thread, the
/// drive, drivers' calls and other apps, each with its icon in its colour, on a track lighter than the panel. The frame
/// (or the moment) is shaded across every lane, its edges in white (a slow frame) or the moment's colour. Under the pointer a
/// stretch is outlined (nothing lights behind it, so the shading only ever means the frame), and its hover says what it
/// was, how long, when it started, whether it was inside the frame and, for a part of the frame, its time in a smooth one.
/// </summary>
public sealed class LanesChart : FrameworkElement
{
    public LanesChart() => KeptPicture.Keep(this);

    public static readonly DependencyProperty LanesProperty = DependencyProperty.Register(nameof(Lanes), typeof(IReadOnlyList<LaneRow>), typeof(LanesChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty FromMsProperty = DependencyProperty.Register(nameof(FromMs), typeof(double), typeof(LanesChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ToMsProperty = DependencyProperty.Register(nameof(ToMs), typeof(double), typeof(LanesChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SpanMsProperty = DependencyProperty.Register(nameof(SpanMs), typeof(double), typeof(LanesChart),
        new FrameworkPropertyMetadata(300.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarkInkProperty = DependencyProperty.Register(nameof(MarkInk), typeof(Brush), typeof(LanesChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SmoothProperty = DependencyProperty.Register(nameof(Smooth), typeof(IReadOnlyList<double>), typeof(LanesChart),
        new FrameworkPropertyMetadata(null));

    public IReadOnlyList<LaneRow>? Lanes { get => (IReadOnlyList<LaneRow>?)GetValue(LanesProperty); set => SetValue(LanesProperty, value); }
    public double FromMs { get => (double)GetValue(FromMsProperty); set => SetValue(FromMsProperty, value); }
    public double ToMs { get => (double)GetValue(ToMsProperty); set => SetValue(ToMsProperty, value); }
    public double SpanMs { get => (double)GetValue(SpanMsProperty); set => SetValue(SpanMsProperty, value); }
    /// <summary>A moment's colour (a recording without a game, or a mark): its edges in it. Null: a slow frame, white edges.</summary>
    public Brush? MarkInk { get => (Brush?)GetValue(MarkInkProperty); set => SetValue(MarkInkProperty, value); }
    /// <summary>Each part's time in a smooth frame (by <see cref="TimePart"/>), for a game lane's hover; null for a moment.</summary>
    public IReadOnlyList<double>? Smooth { get => (IReadOnlyList<double>?)GetValue(SmoothProperty); set => SetValue(SmoothProperty, value); }

    private const double LabelW = 118, LaneH = 32, BarH = 20, FootH = 24;
    private Point? _at;

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 600 : available.Width, (Lanes?.Count ?? 0) * LaneH + FootH);
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _at = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _at = null;
        InvalidateVisual();
    }

    private static string LaneKey(LaneKind kind) => kind switch
    {
        LaneKind.Game => "CpuBrush",
        LaneKind.Drive => "PinkBrush",
        LaneKind.Drivers => "TextBrush",
        _ => "PurpleBrush",
    };

    private static string LaneGlyph(LaneKind kind) => kind switch
    {
        LaneKind.Game => "",
        LaneKind.Drive => "",
        LaneKind.Drivers => "",
        LaneKind.OtherApps => "",
        _ => "",
    };

    private static Brush StretchInk(LaneKind kind, Stretch s) => kind == LaneKind.Game ? PartInk.Of(s.TimePart) : PartInk.Res(LaneKey(kind));

    private static readonly Typeface IconFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    protected override void OnRender(DrawingContext dc)
    {
        if (Lanes is not { Count: > 0 } lanes) return;
        double left = LabelW, width = Math.Max(10, ActualWidth - LabelW - 4), span = Math.Max(1, SpanMs);
        double X(double ms) => left + width * Math.Clamp(ms / span, 0, 1);
        var track = PartInk.Res("HoverBrush");
        double bottom = lanes.Count * LaneH;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        (Rect Rect, Stretch S, LaneRow Lane)? hit = null;
        // The tracks first, the frame's shading over them, then what happened on top.
        for (int i = 0; i < lanes.Count; i++)
        {
            double y = i * LaneH + 6;
            var ink = PartInk.Res(LaneKey(lanes[i].Kind));
            var glyph = new FormattedText(LaneGlyph(lanes[i].Kind), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, IconFace, 13, ink, dpi);
            dc.DrawText(glyph, new Point(0, y + (BarH - glyph.Height) / 2));
            ChartPaint.Text(dc, this, lanes[i].Name, new Point(22, y + BarH / 2), 12, ChartPaint.Muted);
            dc.DrawRoundedRectangle(track, null, new Rect(left, y, width, BarH), 5, 5);
        }
        // The frame or the moment, shaded across every lane, with its edges.
        if (ToMs >= FromMs)
        {
            var edge = MarkInk ?? ChartPaint.TextBrush;
            double x0 = X(FromMs), x1 = Math.Max(X(ToMs), x0 + 2);
            dc.DrawRoundedRectangle(ChartPaint.Brush(ChartPaint.Res("TextColor", 0xFF), 0.06), null, new Rect(x0, 0, x1 - x0, bottom - 4), 4, 4);
            var pen = new Pen(edge, 1.5);
            dc.PushOpacity(0.6);
            dc.DrawLine(pen, new Point(Math.Round(x0) + 0.5, 0), new Point(Math.Round(x0) + 0.5, bottom - 4));
            dc.DrawLine(pen, new Point(Math.Round(x1) + 0.5, 0), new Point(Math.Round(x1) + 0.5, bottom - 4));
            dc.Pop();
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            double y = i * LaneH + 6;
            foreach (var s in lanes[i].Stretches)
            {
                double x0 = X(s.From), x1 = X(s.To);
                var r = new Rect(x0 + 0.5, y, Math.Max(2.5, x1 - x0 - 1), BarH);
                dc.DrawRoundedRectangle(StretchInk(lanes[i].Kind, s), null, r, 3, 3);
                if (_at is { } p && new Rect(r.X - 2, r.Y, r.Width + 4, r.Height).Contains(p)) hit = (r, s, lanes[i]);
            }
        }
        foreach (double t in new[] { 0, span / 3, span * 2 / 3, span })
        {
            var align = t == 0 ? ChartPaint.Align.Left : t >= span ? ChartPaint.Align.Right : ChartPaint.Align.Center;
            ChartPaint.Text(dc, this, $"{t:0} ms", new Point(X(t), bottom + 10), 11, ChartPaint.Label, align);
        }
        if (hit is { } h)
        {
            dc.DrawRoundedRectangle(null, new Pen(ChartPaint.TextBrush, 1.5), new Rect(h.Rect.X - 2, h.Rect.Y - 2, h.Rect.Width + 4, h.Rect.Height + 4), 4, 4);
            DrawTip(dc, h.Rect, h.S, h.Lane);
        }
    }

    private void DrawTip(DrawingContext dc, Rect bar, Stretch s, LaneRow lane)
    {
        bool moment = MarkInk is not null;
        string what = moment ? Lang.T("the moment") : Lang.T("the slow frame");
        double fa = FromMs, fb = ToMs;
        bool before = s.To <= fa, after = s.From >= fb, whole = s.From >= fa && s.To <= fb;
        string inside = before || after ? Lang.T("No") : whole ? Lang.T("Yes") : Lang.T("Partly");
        string where = before ? Lang.T($"{fa - s.To:0.0} ms before {what}") : after ? Lang.T($"{s.From - fb:0.0} ms after {what}") : Lang.T($"inside {what}");
        string title = s.Name is { Length: > 0 } n ? n : lane.Kind == LaneKind.Game ? PartInk.Name(s.TimePart) : lane.Name;
        var facts = new List<RichFact>
        {
            new(Lang.T("STARTS"), Lang.T($"{s.From:0.0} ms in")),
            new(moment ? Lang.T("IN THE MOMENT") : Lang.T("IN THE SLOW FRAME"), inside),
        };
        if (lane.Kind == LaneKind.Game && Smooth is { } smooth && !(before || after) && (int)s.TimePart < smooth.Count)
            facts.Add(new(Lang.T("IN A SMOOTH FRAME"), PartInk.Ms(smooth[(int)s.TimePart])));
        var tip = new RichTip(title)
        {
            Sub = $"{lane.Name}, {where}",
            Big = PartInk.Ms(s.To - s.From),
            Facts = facts,
        };
        RichHover.Draw(dc, this, tip, bar, new Rect(0, -400, ActualWidth, ActualHeight + 800));
    }
}

/// <summary>
/// A close-up's moments along the recording (redesign mock-up 2026-12-10): a thick track, a marker each in the moment's
/// colour, the opened one larger with a ring. Hover: what the moment was and when; a click opens it.
/// </summary>
public sealed class MomentsStrip : FrameworkElement
{
    public static readonly DependencyProperty MomentsProperty = DependencyProperty.Register(nameof(Moments), typeof(IReadOnlyList<MomentDot>), typeof(MomentsStrip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(nameof(Selected), typeof(int), typeof(MomentsStrip),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty StartMsProperty = DependencyProperty.Register(nameof(StartMs), typeof(long), typeof(MomentsStrip),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EndMsProperty = DependencyProperty.Register(nameof(EndMs), typeof(long), typeof(MomentsStrip),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<MomentDot>? Moments { get => (IReadOnlyList<MomentDot>?)GetValue(MomentsProperty); set => SetValue(MomentsProperty, value); }
    public int Selected { get => (int)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public long StartMs { get => (long)GetValue(StartMsProperty); set => SetValue(StartMsProperty, value); }
    public long EndMs { get => (long)GetValue(EndMsProperty); set => SetValue(EndMsProperty, value); }

    private int _hover = -1;

    public MomentsStrip()

    {

        KeptPicture.Keep(this);

        Focusable = true;

    }

    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    private double X(long ms) => EndMs > StartMs ? 14 + (ActualWidth - 28) * Math.Clamp((ms - StartMs) / (double)(EndMs - StartMs), 0, 1) : 14;

    private int Near(Point p)
    {
        if (Moments is not { Count: > 0 } m) return -1;
        int best = -1;
        double bestD = 12;
        for (int i = 0; i < m.Count; i++)
        {
            double d = Math.Abs(X(m[i].AtMs) - p.X);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = Near(e.GetPosition(this));
        if (h == _hover) return;
        _hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        int h = Near(e.GetPosition(this));
        if (h >= 0) Selected = h;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double y = 18;
        dc.DrawRoundedRectangle(PartInk.Res("HoverBrush"), null, new Rect(4, y - 4, Math.Max(0, ActualWidth - 8), 8), 4, 4);
        if (EndMs > StartMs)
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(StartMs).LocalDateTime;
            var first = start.AddSeconds(60 - start.Second).AddMilliseconds(-start.Millisecond);
            for (var t = first; t <= DateTimeOffset.FromUnixTimeMilliseconds(EndMs).LocalDateTime; t = t.AddMinutes(1))
                ChartPaint.Text(dc, this, ChartZoom.Clock(t), new Point(X(new DateTimeOffset(t).ToUnixTimeMilliseconds()), y + 28), 11, ChartPaint.Label, ChartPaint.Align.Center);
        }
        if (Moments is not { Count: > 0 } m) return;
        for (int i = 0; i < m.Count; i++)
        {
            bool sel = i == Selected;
            var c = new Point(X(m[i].AtMs), y);
            if (sel) dc.DrawEllipse(null, new Pen(ChartPaint.TextBrush, 2), c, 13, 13);
            dc.DrawEllipse(m[i].Ink, new Pen(PartInk.Res("SurfaceBrush"), 3), c, sel ? 10 : 8, sel ? 10 : 8);
        }
        if (_hover >= 0 && _hover < m.Count)
        {
            var d = m[_hover];
            var tip = new RichTip(d.Title) { Sub = d.When, Big = d.Big, BigWord = d.BigWord, Foot = Lang.T("Click to open it") };
            RichHover.Draw(dc, this, tip, new Rect(X(d.AtMs) - 10, 0, 20, 36), new Rect(0, 0, ActualWidth, ActualHeight + 300));
        }
    }
}

/// <summary>A moment as the strip draws it.</summary>
public sealed record MomentDot(long AtMs, Brush Ink, string Title, string When, string Big, string BigWord);
