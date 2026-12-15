using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>
/// The time on the battery, stretch by stretch side by side (1.24, approved mock-up): the battery's level over what it
/// gives, each minute as Windows read it. The time on the charger in between is left out, with a bolt in its place, so a
/// week of short stretches stays readable. The pointer lights one minute in both.
/// </summary>
public sealed class BatteryChart : FrameworkElement
{
    public BatteryChart() => KeptPicture.Keep(this);

    public static readonly DependencyProperty StretchesProperty = DependencyProperty.Register(
        nameof(Stretches), typeof(IReadOnlyList<BatteryStretch>), typeof(BatteryChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TipProperty = DependencyProperty.Register(
        nameof(Tip), typeof(Func<BatteryStretch, BatteryMinute, RichTip>), typeof(BatteryChart), new PropertyMetadata(null));
    public static readonly DependencyProperty HasDrawProperty = DependencyProperty.Register(
        nameof(HasDraw), typeof(bool), typeof(BatteryChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<BatteryStretch>? Stretches { get => (IReadOnlyList<BatteryStretch>?)GetValue(StretchesProperty); set => SetValue(StretchesProperty, value); }
    public Func<BatteryStretch, BatteryMinute, RichTip>? Tip { get => (Func<BatteryStretch, BatteryMinute, RichTip>?)GetValue(TipProperty); set => SetValue(TipProperty, value); }
    /// <summary>What the battery gives is on record: the lower part; without it the level has the whole height.</summary>
    public bool HasDraw { get => (bool)GetValue(HasDrawProperty); set => SetValue(HasDrawProperty, value); }

    private const double AxisW = 46, Gap = 26, FootH = 36, LaneGap = 16, RiseAbove = 160;

    private Point? _pointer;

    protected override void OnMouseMove(MouseEventArgs e) { _pointer = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _pointer = null; InvalidateVisual(); }
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Stretches is not { Count: > 0 } list || ActualWidth < 120 || ActualHeight < 120) return;
        var level = ChartPaint.Brush(ChartPaint.Res("IndigoColor", 0x80));
        var draw = ChartPaint.Brush(ChartPaint.Res("PinkColor", 0x80));
        double bottom = ActualHeight - FootH, all = bottom - 4;
        double levelH = HasDraw ? Math.Round((all - LaneGap) * 0.63) : all;
        var levelBox = new Rect(AxisW, 4, Math.Max(1, ActualWidth - AxisW - 2), levelH);
        var drawBox = HasDraw ? new Rect(AxisW, 4 + levelH + LaneGap, levelBox.Width, all - levelH - LaneGap) : Rect.Empty;
        double most = HasDraw ? list.SelectMany(s => s.Minutes).Select(m => m.Draw ?? 0).DefaultIfEmpty(0).Max() : 0;
        double top = HasDraw ? PowerChart.NiceTop(most) : 1;

        // The stretches' places: each wide enough to read, the rest shared by how long each was.
        double room = levelBox.Width - Gap * (list.Count - 1), least = Math.Min(96, room / list.Count * 0.6), spare = room - least * list.Count;
        double total = list.Sum(s => (double)s.Length);
        var places = new List<Rect>();
        double x = levelBox.Left;
        foreach (var s in list)
        {
            double w = least + spare * s.Length / total;
            places.Add(new Rect(x, 2, w, bottom - 2));
            x += w + Gap;
        }
        foreach (var p in places) dc.DrawRoundedRectangle(ChartPaint.Track, null, p, 6, 6);

        var grid = new Pen(ChartPaint.Grid, 1) { DashStyle = new DashStyle([3, 4], 0) };
        grid.Freeze();
        void Axis(double y, string text)
        {
            dc.DrawLine(grid, new Point(levelBox.Left, Math.Round(y) + 0.5), new Point(levelBox.Right, Math.Round(y) + 0.5));
            ChartPaint.Text(dc, this, text, new Point(AxisW - 8, y), 11, ChartPaint.Label, ChartPaint.Align.Right);
        }
        double YL(double v) => levelBox.Bottom - 8 - Math.Clamp(v, 0, 100) / 100 * (levelBox.Height - 14);
        double YD(double v) => drawBox.Bottom - 2 - Math.Clamp(v / top, 0, 1) * (drawBox.Height - 6);
        foreach (int v in (int[])[0, 50, 100]) Axis(YL(v), $"{v}%");
        if (HasDraw) foreach (double share in (double[])[0, 0.5, 1]) Axis(YD(top * share), $"{(top * share).ToString("0.#", CultureInfo.CurrentCulture)} W");

        var levelPen = new Pen(level, 2) { LineJoin = PenLineJoin.Round };
        levelPen.Freeze();
        var drawPen = new Pen(draw, 1.3) { LineJoin = PenLineJoin.Round };
        drawPen.Freeze();
        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            var p = places[i];
            double X(int m) => s.Minutes.Count < 2 ? p.Left + p.Width / 2 : p.Left + p.Width * m / (s.Minutes.Count - 1);
            dc.PushClip(new RectangleGeometry(p, 6, 6));
            Area(m => s.Minutes[m].Level, YL, YL(0), levelPen, level, 0.12);
            if (HasDraw) Area(m => s.Minutes[m].Draw, YD, YD(0), drawPen, draw, 0.18);
            dc.Pop();
            // Its day, and from when to when, as much as fits.
            Foot(s.From.ToString(p.Width > 130 ? "ddd d MMM" : "ddd d", CultureInfo.CurrentCulture), 4, ChartPaint.Label);
            string from = TimeText.At(s.From, "h:mm tt"), to = TimeText.At(s.To, "h:mm tt");
            string span = Lang.T($"{from} to {to}");
            Foot(ChartPaint.Width(this, span, 11, ChartPaint.Faint) <= p.Width + Gap - 8 ? span : from, 19, ChartPaint.Faint);
            if (i < list.Count - 1 && s.ChargedBefore(list[i + 1]))
            {
                var bolt = new FormattedText("\uE945", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, 12, ChartPaint.Faint, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(bolt, new Point(p.Right + (Gap - bolt.Width) / 2, levelBox.Top + levelBox.Height / 2 - bolt.Height / 2));
            }

            void Foot(string text, double down, Brush brush) => ChartPaint.Text(dc, this, text, new Point(p.Left + 4, bottom + down), 11, brush, middle: false);

            // A line over its faint area, broken where a minute gave nothing.
            void Area(Func<int, double?> value, Func<double, double> y, double floor, Pen pen, Brush brush, double opacity)
            {
                int m = 0;
                while (m < s.Minutes.Count)
                {
                    if (value(m) is null) { m++; continue; }
                    int end = m;
                    while (end + 1 < s.Minutes.Count && value(end + 1) is not null) end++;
                    StreamGeometry line = new(), area = new();
                    using (var g = line.Open())
                    using (var a = area.Open())
                    {
                        a.BeginFigure(new Point(X(m), floor), true, true);
                        for (int k = m; k <= end; k++)
                        {
                            var at = new Point(X(k), y(value(k)!.Value));
                            if (k == m) g.BeginFigure(at, false, false);
                            else g.LineTo(at, true, true);
                            a.LineTo(at, false, false);
                        }
                        a.LineTo(new Point(X(end), floor), false, false);
                    }
                    line.Freeze();
                    area.Freeze();
                    dc.PushOpacity(opacity);
                    dc.DrawGeometry(brush, null, area);
                    dc.Pop();
                    dc.DrawGeometry(null, pen, line);
                    m = end + 1;
                }
            }
        }

        if (_pointer is not { } at2) return;
        int hit = places.FindIndex(p => at2.X >= p.Left && at2.X <= p.Right);
        if (hit < 0 || Tip is not { } tip) return;
        {
            var s = list[hit];
            var p = places[hit];
            int m = s.Minutes.Count < 2 ? 0 : Math.Clamp((int)Math.Round((at2.X - p.Left) / p.Width * (s.Minutes.Count - 1)), 0, s.Minutes.Count - 1);
            double mx = s.Minutes.Count < 2 ? p.Left + p.Width / 2 : p.Left + p.Width * m / (s.Minutes.Count - 1);
            var guide = new Pen(ChartPaint.Cursor, 1);
            guide.Freeze();
            dc.DrawLine(guide, new Point(Math.Round(mx) + 0.5, p.Top), new Point(Math.Round(mx) + 0.5, p.Bottom));
            var rim = new Pen(ChartPaint.TooltipBg, 2);
            rim.Freeze();
            dc.DrawEllipse(level, rim, new Point(mx, YL(s.Minutes[m].Level)), 4, 4);
            if (HasDraw && s.Minutes[m].Draw is double w) dc.DrawEllipse(draw, rim, new Point(mx, YD(w)), 4, 4);
            RichHover.Draw(dc, this, tip(s, s.Minutes[m]), new Rect(mx, p.Top, 1, p.Height), new Rect(0, -RiseAbove, ActualWidth, ActualHeight + RiseAbove));
        }
    }

    private static readonly Typeface Icons = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
}
