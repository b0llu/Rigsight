using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>
/// The "Over the months" tile's small chart (approved mock-up 2026-11-14): a bar a week, the first weeks' level as a
/// dashed line, the last bar in its own colour (amber when the part moved), or a period's weeks lit. The scale spans at least
/// <see cref="MinSpan"/> of the figure's own unit, so a part that holds steady draws flat. It answers the pointer with
/// that week's text, the bar lit and the others dimmed.
/// </summary>
public sealed class WearBars : FrameworkElement
{
    public static readonly DependencyProperty WeeksProperty = DependencyProperty.Register(
        nameof(Weeks), typeof(IReadOnlyList<WearWeek>), typeof(WearBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BaseProperty = DependencyProperty.Register(
        nameof(Base), typeof(double?), typeof(WearBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MinSpanProperty = DependencyProperty.Register(
        nameof(MinSpan), typeof(double), typeof(WearBars), new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(WearBars), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LastFillProperty = DependencyProperty.Register(
        nameof(LastFill), typeof(Brush), typeof(WearBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>What to say under the pointer, a text for each week.</summary>
    public static readonly DependencyProperty TipsProperty = DependencyProperty.Register(
        nameof(Tips), typeof(IReadOnlyList<string>), typeof(WearBars), new PropertyMetadata(null));

    /// <summary>A period whose weeks are lit and the others dimmed (the Fans page's period, 2026-12-08); none: the last week stands out.</summary>
    public static readonly DependencyProperty LitFromProperty = DependencyProperty.Register(
        nameof(LitFrom), typeof(DateTime?), typeof(WearBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LitToProperty = DependencyProperty.Register(
        nameof(LitTo), typeof(DateTime?), typeof(WearBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<WearWeek>? Weeks { get => (IReadOnlyList<WearWeek>?)GetValue(WeeksProperty); set => SetValue(WeeksProperty, value); }
    public DateTime? LitFrom { get => (DateTime?)GetValue(LitFromProperty); set => SetValue(LitFromProperty, value); }
    public DateTime? LitTo { get => (DateTime?)GetValue(LitToProperty); set => SetValue(LitToProperty, value); }
    public double? Base { get => (double?)GetValue(BaseProperty); set => SetValue(BaseProperty, value); }
    public double MinSpan { get => (double)GetValue(MinSpanProperty); set => SetValue(MinSpanProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? LastFill { get => (Brush?)GetValue(LastFillProperty); set => SetValue(LastFillProperty, value); }
    public IReadOnlyList<string>? Tips { get => (IReadOnlyList<string>?)GetValue(TipsProperty); set => SetValue(TipsProperty, value); }

    private readonly ToolTip _tip = new() { Placement = PlacementMode.Relative, IsHitTestVisible = false };
    private int _hover = -1;

    public WearBars()
    {

        KeptPicture.Keep(this);
        Unloaded += (_, _) => HideTip();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideTip(); };
    }

    private void HideTip()
    {
        _hover = -1;
        _tip.IsOpen = false;
    }

    private const double Gap = 3;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Weeks is not { Count: >= 1 } weeks || ActualWidth < 8) return;
        double x = e.GetPosition(this).X;
        int i = Math.Clamp((int)(x / (ActualWidth / weeks.Count)), 0, weeks.Count - 1);
        if (i == _hover) return;
        _hover = i;
        _tip.Content = Tips is { } tips && i < tips.Count ? tips[i] : null;
        _tip.PlacementTarget = this;
        _tip.HorizontalOffset = Math.Max(0, x - 60);
        _tip.VerticalOffset = -54;
        _tip.IsOpen = IsLoaded && _tip.Content is not null;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        HideTip();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Weeks is not { Count: >= 1 } weeks || ActualWidth < 8 || ActualHeight < 8) return;
        var values = weeks.Select(w => w.Value).ToList();
        double lo = Math.Min(values.Min(), Base ?? values[0]), hi = Math.Max(values.Max(), Base ?? values[0]);
        if (hi - lo < MinSpan) (lo, hi) = ((lo + hi - MinSpan) / 2, (lo + hi + MinSpan) / 2);
        // Bars stand on a floor below the lowest, so a steady part's bars are all a good height (not slivers).
        double HeightOf(double v) => ActualHeight * (0.45 + 0.5 * (v - lo) / (hi - lo));
        var axis = (Brush)Application.Current.FindResource("StrokeBrush");
        dc.DrawRectangle(axis, null, new Rect(0, ActualHeight - 1, ActualWidth, 1));
        double w = (ActualWidth - Gap * (weeks.Count - 1)) / weeks.Count;
        for (int i = 0; i < weeks.Count; i++)
        {
            double h = HeightOf(values[i]);
            var brush = i == weeks.Count - 1 && LastFill is not null ? LastFill : Fill;
            double opacity = _hover >= 0 ? (i == _hover ? 1 : 0.4)
                : LitFrom is DateTime a && LitTo is DateTime z ? (weeks[i].Start < z && weeks[i].Start.AddDays(7) > a ? 1 : 0.35)
                : i == weeks.Count - 1 ? 1 : 0.8;
            dc.PushOpacity(opacity);
            var rect = new Rect(i * (w + Gap), ActualHeight - 1 - h, Math.Max(1, w), h);
            dc.DrawRoundedRectangle(brush, null, rect, Math.Min(2, w / 2), Math.Min(2, w / 2));
            dc.Pop();
        }
        if (Base is double b)
        {
            var pen = new Pen((Brush)Application.Current.FindResource("MutedBrush"), 1) { DashStyle = new DashStyle([3, 3], 0) };
            double y = Math.Round(ActualHeight - 1 - HeightOf(b)) + 0.5;
            dc.PushOpacity(0.6);
            dc.DrawLine(pen, new Point(0, y), new Point(ActualWidth, y));
            dc.Pop();
        }
    }
}

/// <summary>
/// The cooling chart on Temperatures (approved mock-up 2026-11-14): a part's weekly figure as a line over its usual,
/// a dashed line, its first and last weeks marked and labelled, the last in amber when it left its usual. Charts that sit
/// together are given one scale (<see cref="ScaleLow"/>, <see cref="ScaleSpan"/>) so a flat line is truly flat. The
/// pointer picks a week: a guide line, the point lit, and that week's text.
/// </summary>
public sealed class WearLine : FrameworkElement
{
    public static readonly DependencyProperty WeeksProperty = DependencyProperty.Register(
        nameof(Weeks), typeof(IReadOnlyList<WearWeek>), typeof(WearLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BandLowProperty = DependencyProperty.Register(
        nameof(BandLow), typeof(double?), typeof(WearLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BandHighProperty = DependencyProperty.Register(
        nameof(BandHigh), typeof(double?), typeof(WearLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ScaleLowProperty = DependencyProperty.Register(
        nameof(ScaleLow), typeof(double), typeof(WearLine), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ScaleSpanProperty = DependencyProperty.Register(
        nameof(ScaleSpan), typeof(double), typeof(WearLine), new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(WearLine), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MovedProperty = DependencyProperty.Register(
        nameof(Moved), typeof(bool), typeof(WearLine), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FirstLabelProperty = DependencyProperty.Register(
        nameof(FirstLabel), typeof(string), typeof(WearLine), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LastLabelProperty = DependencyProperty.Register(
        nameof(LastLabel), typeof(string), typeof(WearLine), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TipsProperty = DependencyProperty.Register(
        nameof(Tips), typeof(IReadOnlyList<RichTip>), typeof(WearLine), new PropertyMetadata(null));
    /// <summary>How many weeks, from the first, are an older part's: drawn faint, a line of their own (1.24).</summary>
    public static readonly DependencyProperty OldCountProperty = DependencyProperty.Register(
        nameof(OldCount), typeof(int), typeof(WearLine), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>"New GPU", over the line where the new part came in.</summary>
    public static readonly DependencyProperty SwapLabelProperty = DependencyProperty.Register(
        nameof(SwapLabel), typeof(string), typeof(WearLine), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<WearWeek>? Weeks { get => (IReadOnlyList<WearWeek>?)GetValue(WeeksProperty); set => SetValue(WeeksProperty, value); }
    public double? BandLow { get => (double?)GetValue(BandLowProperty); set => SetValue(BandLowProperty, value); }
    public double? BandHigh { get => (double?)GetValue(BandHighProperty); set => SetValue(BandHighProperty, value); }
    /// <summary>The scale's bottom (the figure's unit); NaN: from the line itself.</summary>
    public double ScaleLow { get => (double)GetValue(ScaleLowProperty); set => SetValue(ScaleLowProperty, value); }
    public double ScaleSpan { get => (double)GetValue(ScaleSpanProperty); set => SetValue(ScaleSpanProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public bool Moved { get => (bool)GetValue(MovedProperty); set => SetValue(MovedProperty, value); }
    public string FirstLabel { get => (string)GetValue(FirstLabelProperty); set => SetValue(FirstLabelProperty, value); }
    public string LastLabel { get => (string)GetValue(LastLabelProperty); set => SetValue(LastLabelProperty, value); }
    public IReadOnlyList<RichTip>? Tips { get => (IReadOnlyList<RichTip>?)GetValue(TipsProperty); set => SetValue(TipsProperty, value); }
    public int OldCount { get => (int)GetValue(OldCountProperty); set => SetValue(OldCountProperty, value); }
    public string SwapLabel { get => (string)GetValue(SwapLabelProperty); set => SetValue(SwapLabelProperty, value); }

    private readonly RichPopup _tip;
    private int _hover = -1;
    private const double PadX = 8, PadY = 22, Label = 12;

    public WearLine()
    {

        KeptPicture.Keep(this);
        _tip = new RichPopup(this);
        Unloaded += (_, _) => HideTip();
        IsVisibleChanged += (_, _) => { if (!IsVisible) HideTip(); };
    }

    private void HideTip()
    {
        _hover = -1;
        _tip.Hide();
    }

    // The stretch of the chart a week takes, lit under the pointer.
    private Rect Column(int i, int count)
    {
        double w = count < 2 ? ActualWidth : (ActualWidth - 2 * PadX) / (count - 1), x = XOf(i, count);
        double left = Math.Max(0, x - w / 2), right = Math.Min(ActualWidth, x + w / 2);
        return new Rect(left, 0, Math.Max(1, right - left), ActualHeight);
    }

    private double XOf(int i, int count) => count < 2 ? ActualWidth / 2 : PadX + (ActualWidth - 2 * PadX) * i / (count - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Weeks is not { Count: >= 1 } weeks || ActualWidth < 20) return;
        double x = e.GetPosition(this).X;
        int i = weeks.Count < 2 ? 0 : Math.Clamp((int)Math.Round((x - PadX) / (ActualWidth - 2 * PadX) * (weeks.Count - 1)), 0, weeks.Count - 1);
        if (i == _hover) return;
        _hover = i;
        if (Tips is { } tips && i < tips.Count) _tip.Show(tips[i], Column(i, weeks.Count));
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
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Weeks is not { Count: >= 1 } weeks || ActualWidth < 20 || ActualHeight < 40) return;
        var values = weeks.Select(w => w.Value).ToList();
        double lo = double.IsNaN(ScaleLow) ? Math.Min(values.Min(), BandLow ?? values.Min()) - 1 : ScaleLow;
        double span = Math.Max(ScaleSpan, 1);
        double YOf(double v) => PadY + (ActualHeight - 2 * PadY) * (1 - (v - lo) / span);
        var amber = (Brush)Application.Current.FindResource("WarmBrush");
        var muted = (Brush)Application.Current.FindResource("MutedBrush");
        var faint = (Brush)Application.Current.FindResource("FaintBrush");

        if (BandLow is double bl && BandHigh is double bh)
        {
            double y = Math.Round(YOf((bl + bh) / 2)) + 0.5;
            var dash = new Pen(Stroke, 1.2) { DashStyle = new DashStyle([3, 3], 0) };
            dc.PushOpacity(0.6);
            dc.DrawLine(dash, new Point(0, y), new Point(ActualWidth, y));
            dc.Pop();
        }

        int old = Math.Clamp(OldCount, 0, weeks.Count);
        var pen = new Pen(Stroke, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = old; i < values.Count; i++)
                if (i == old) g.BeginFigure(new Point(XOf(i, weeks.Count), YOf(values[i])), false, false);
                else g.LineTo(new Point(XOf(i, weeks.Count), YOf(values[i])), true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
        if (old > 0)
        {
            // The part before: faint, its own line; then where the new one came in.
            var before = new StreamGeometry();
            using (var g = before.Open())
                for (int i = 0; i < old; i++)
                    if (i == 0) g.BeginFigure(new Point(XOf(i, weeks.Count), YOf(values[i])), false, false);
                    else g.LineTo(new Point(XOf(i, weeks.Count), YOf(values[i])), true, true);
            before.Freeze();
            dc.PushOpacity(0.35);
            dc.DrawGeometry(null, pen, before);
            dc.Pop();
            double step = weeks.Count < 2 ? 0 : XOf(1, weeks.Count) - XOf(0, weeks.Count);
            double sx = Math.Round(Math.Min(ActualWidth - 1, old < weeks.Count ? XOf(old, weeks.Count) - step / 2 : XOf(old - 1, weeks.Count) + step / 2)) + 0.5;
            var line = new Pen(Stroke, 1) { DashStyle = new DashStyle([3, 3], 0) };
            dc.DrawLine(line, new Point(sx, 14), new Point(sx, ActualHeight));
            bool left = sx > ActualWidth / 2;
            if (SwapLabel.Length > 0) ChartPaint.Text(dc, this, SwapLabel, new Point(left ? sx - 5 : sx + 5, 6), Label, Stroke, left ? ChartPaint.Align.Right : ChartPaint.Align.Left, bold: true);
        }

        if (_hover >= 0 && _hover < weeks.Count)
        {
            RichHover.Lit(dc, Column(_hover, weeks.Count));
            dc.DrawEllipse(Stroke, null, new Point(XOf(_hover, weeks.Count), YOf(values[_hover])), 4.5, 4.5);
        }

        // The first and last weeks, marked and labelled: the change reads without an axis. The first label over its
        // point and the last under it (ChatGPT's review, 2026-12-15), each on the other side when the line or the dashed
        // usual level under it would touch it, and never against the box's edge.
        var first = new Point(XOf(0, weeks.Count), YOf(values[0]));
        var last = new Point(XOf(weeks.Count - 1, weeks.Count), YOf(values[^1]));
        if (old > 0) dc.PushOpacity(0.35);
        dc.DrawEllipse(Stroke, null, first, 4, 4);
        if (old > 0) dc.Pop();
        if (old < weeks.Count) dc.DrawEllipse(Moved ? amber : Stroke, null, last, 4.5, 4.5);
        double? band = BandLow is double l && BandHigh is double h ? YOf((l + h) / 2) : null;
        var points = values.Select((v, i) => new Point(XOf(i, weeks.Count), YOf(v))).ToList();
        if (FirstLabel.Length > 0)
            ChartPaint.Text(dc, this, FirstLabel, new Point(0, LabelY(FirstLabel, faint, 0, above: true, points, band)), Label, faint);
        if (LastLabel.Length > 0)
        {
            var brush = Moved ? amber : faint;
            double width = ChartPaint.Width(this, LastLabel, Label, brush);
            ChartPaint.Text(dc, this, LastLabel, new Point(ActualWidth, LabelY(LastLabel, brush, ActualWidth - width, above: false, points, band)), Label, brush, ChartPaint.Align.Right);
        }
    }

    /// <summary>
    /// Where a label's middle goes: on the side asked for when it clears the line and the usual level across its width,
    /// else the other side, else whichever side clears the line alone; at least <see cref="Edge"/> from the box's edges.
    /// </summary>
    private double LabelY(string text, Brush brush, double left, bool above, IReadOnlyList<Point> points, double? band)
    {
        double right = left + ChartPaint.Width(this, text, Label, brush), half = Label * 0.7;
        var line = LineYs(points, left - 4, right + 4);
        var all = band is double b ? [.. line, b] : line;
        double? Fit(IReadOnlyList<double> under, bool up)
        {
            double y = under.Count == 0 ? (up ? Edge + half : ActualHeight - Edge - half)
                : up ? under.Min() - Gap - half : under.Max() + Gap + half;
            return y - half >= Edge && y + half <= ActualHeight - Edge ? y : null;
        }
        return Fit(all, above) ?? Fit(all, !above) ?? Fit(line, above) ?? Fit(line, !above)
            ?? Math.Clamp(above ? line.DefaultIfEmpty(ActualHeight / 2).Min() - Gap - half : line.DefaultIfEmpty(ActualHeight / 2).Max() + Gap + half, Edge + half, ActualHeight - Edge - half);
    }

    /// <summary>The line's heights between two x: its points there and where it crosses each end.</summary>
    private static List<double> LineYs(IReadOnlyList<Point> points, double from, double to)
    {
        var ys = new List<double>();
        for (int i = 0; i < points.Count; i++)
        {
            if (points[i].X >= from && points[i].X <= to) ys.Add(points[i].Y);
            if (i == 0) continue;
            var (a, c) = (points[i - 1], points[i]);
            foreach (double x in new[] { from, to })
                if (x > a.X && x < c.X) ys.Add(a.Y + (c.Y - a.Y) * (x - a.X) / (c.X - a.X));
        }
        return ys;
    }

    /// <summary>A label's room from the line and from the box's edges (px).</summary>
    private const double Gap = 6, Edge = 2;
}
