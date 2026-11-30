using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core.Reports;

namespace Rigsight.Controls;

/// <summary>
/// The lane under the temperature chart (1.24, approved mock-up, the user check's L06 and R08): what was in front along
/// the time the chart shows (a game, another app, nothing), or the CPU's and the GPU's load. Drawn in line with the
/// chart's plot, and lit with it: the pointer over either lights the same minute in both.
/// </summary>
public sealed class FrontLane : FrameworkElement
{
    public static readonly DependencyProperty ChartProperty = DependencyProperty.Register(
        nameof(Chart), typeof(LineChart), typeof(FrontLane), new PropertyMetadata(null, (d, e) => ((FrontLane)d).Follow(e.OldValue as LineChart, e.NewValue as LineChart)));
    public static readonly DependencyProperty StretchesProperty = DependencyProperty.Register(
        nameof(Stretches), typeof(IReadOnlyList<LaneStretch>), typeof(FrontLane), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LoadsProperty = DependencyProperty.Register(
        nameof(Loads), typeof(IReadOnlyList<LaneLoad>), typeof(FrontLane), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowLoadProperty = DependencyProperty.Register(
        nameof(ShowLoad), typeof(bool), typeof(FrontLane), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GameBrushProperty = DependencyProperty.Register(
        nameof(GameBrush), typeof(Brush), typeof(FrontLane), new FrameworkPropertyMetadata(Brushes.SlateBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public LineChart? Chart { get => (LineChart?)GetValue(ChartProperty); set => SetValue(ChartProperty, value); }
    public IReadOnlyList<LaneStretch>? Stretches { get => (IReadOnlyList<LaneStretch>?)GetValue(StretchesProperty); set => SetValue(StretchesProperty, value); }
    public IReadOnlyList<LaneLoad>? Loads { get => (IReadOnlyList<LaneLoad>?)GetValue(LoadsProperty); set => SetValue(LoadsProperty, value); }
    /// <summary>The loads rather than what was in front.</summary>
    public bool ShowLoad { get => (bool)GetValue(ShowLoadProperty); set => SetValue(ShowLoadProperty, value); }
    /// <summary>A game's stretches (indigo: the parts' own colours are the lines').</summary>
    public Brush GameBrush { get => (Brush)GetValue(GameBrushProperty); set => SetValue(GameBrushProperty, value); }

    internal const double GameOpacity = 0.55, AppOpacity = 0.22;

    private readonly ChartLayer _over;

    public FrontLane()
    {
        _over = new ChartLayer(DrawOver);
        AddVisualChild(_over);
        SetResourceReference(GameBrushProperty, "IndigoBrush");
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _over;
    protected override Size MeasureOverride(Size available) { _over.Measure(available); return new Size(); }
    protected override Size ArrangeOverride(Size final) { _over.Arrange(new Rect(final)); return final; }

    private void Follow(LineChart? old, LineChart? now)
    {
        if (old is not null) { old.ShownSpanChanged -= InvalidateVisual; old.PointerMoved -= Guide; }
        if (now is not null) { now.ShownSpanChanged += InvalidateVisual; now.PointerMoved += Guide; }
        InvalidateVisual();
    }

    private void Guide() => _over.InvalidateVisual();

    protected override void OnMouseMove(MouseEventArgs e) => Chart?.PointerFromLane(e.GetPosition(this).X);
    protected override void OnMouseLeave(MouseEventArgs e) => Chart?.PointerFromLane(null);
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnRender(DrawingContext dc)
    {
        if (Chart?.ShownSpan is not var (from, to, left, right) || to <= from || right - left < 20) return;
        right = Math.Min(right, ActualWidth);
        var lane = new Rect(left, 0, Math.Max(1, right - left), ActualHeight);
        dc.DrawRoundedRectangle(ChartPaint.Track, null, lane, 6, 6);
        double X(long t) => left + (right - left) * (t - from) / (to - from);
        dc.PushClip(new RectangleGeometry(lane, 6, 6));
        if (!ShowLoad)
        {
            foreach (var s in Stretches ?? [])
            {
                if (s.To <= from || s.From >= to) continue;
                double a = Math.Max(left, X(s.From)), b = Math.Min(right, X(s.To));
                var fill = s.IsGame ? GameBrush : ChartPaint.Muted;
                dc.PushOpacity(s.IsGame ? GameOpacity : AppOpacity);
                dc.DrawRoundedRectangle(fill, null, new Rect(a, 4, Math.Max(1, b - a), Math.Max(1, ActualHeight - 8)), Math.Min(4, (b - a) / 2), 4);
                dc.Pop();
                if (b - a < 64) continue;
                var name = ChartPaint.Format(this, s.Name, 11.5, s.IsGame ? ChartPaint.TextBrush : ChartPaint.Muted);
                name.MaxTextWidth = b - a - 14;
                name.MaxLineCount = 1;
                name.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(name, new Point(a + 8, (ActualHeight - name.Height) / 2));
            }
        }
        else
        {
            Line(l => l.Cpu, ChartPaint.CpuBrush);
            Line(l => l.Gpu, ChartPaint.Brush(ChartPaint.Gpu));
        }
        dc.Pop();

        // The loads, 0 to 100%, one point a pixel at the most (their average), broken where nothing was read.
        void Line(Func<LaneLoad, double> value, Brush brush)
        {
            if (Loads is not { Count: > 0 } loads) return;
            var pen = new Pen(brush, 1.3) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                bool open = false;
                double sum = 0;
                int n = 0, column = int.MinValue;
                void Put()
                {
                    if (n == 0) return;
                    var p = new Point(column, ActualHeight - 3 - Math.Clamp(sum / n, 0, 100) / 100 * (ActualHeight - 6));
                    if (!open) { g.BeginFigure(p, false, false); open = true; }
                    else g.LineTo(p, true, true);
                    (sum, n) = (0, 0);
                }
                foreach (var l in loads)
                {
                    if (l.At < from || l.At > to) continue;
                    double v = value(l);
                    if (double.IsNaN(v)) { Put(); open = false; continue; }
                    int c = (int)X(l.At);
                    if (c != column) { Put(); column = c; }
                    sum += v;
                    n++;
                }
                Put();
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }

    private void DrawOver(DrawingContext dc)
    {
        if (Chart is not { PointerX: double x, ShownSpan: var (_, _, left, right) } || x < left || x > right) return;
        var pen = new Pen(ChartPaint.Cursor, 1);
        pen.Freeze();
        dc.DrawLine(pen, new Point(Math.Round(x) + 0.5, 0), new Point(Math.Round(x) + 0.5, ActualHeight));
    }
}
