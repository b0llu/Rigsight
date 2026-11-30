using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// A bar of <see cref="MemoryUseChart"/>: its average and its highest (% of the memory; null: not recorded), the word
/// under it where it has one, and its hover. One still to come (an hour of today) is empty and says nothing.
/// </summary>
public sealed record MemoryBar(double? Average, double? Highest, string Axis, RichTip? Tip, bool ToCome = false);

/// <summary>
/// The whole PC's memory in use, a bar an hour, a day or a month (1.24): the average over the highest behind it, the
/// usual as a dotted line, nothing where nothing was recorded (its hover says so). Always 0 to 100%. The bar under the pointer
/// lights its column and says the rest in a rich hover.
/// </summary>
public sealed class MemoryUseChart : FrameworkElement
{
    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(nameof(Bars), typeof(IReadOnlyList<MemoryBar>), typeof(MemoryUseChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MemoryUseChart)d).Leave()));
    public IReadOnlyList<MemoryBar>? Bars { get => (IReadOnlyList<MemoryBar>?)GetValue(BarsProperty); set => SetValue(BarsProperty, value); }

    public static readonly DependencyProperty UsualProperty = DependencyProperty.Register(nameof(Usual), typeof(double?), typeof(MemoryUseChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>How full it usually is (%), as a line across; null: none.</summary>
    public double? Usual { get => (double?)GetValue(UsualProperty); set => SetValue(UsualProperty, value); }

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(MemoryUseChart),
        new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    private const double Left = 34, Foot = 18, Top = 8;

    private readonly RichToolTip _tip = new() { Placement = PlacementMode.Relative };
    private int _hover = -1;

    public MemoryUseChart()
    {
        Unloaded += (_, _) => Leave();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Leave(); };
    }

    private void Leave()
    {
        _hover = -1;
        _tip.IsOpen = false;
    }

    private Rect Plot => new(Left, Top, Math.Max(1, ActualWidth - Left), Math.Max(1, ActualHeight - Foot - Top));

    /// <summary>The bar's own column, from the chart's top to its floor.</summary>
    private Rect Column(int i, int count)
    {
        var plot = Plot;
        double slot = plot.Width / count;
        return new Rect(plot.Left + i * slot, plot.Top, slot, plot.Height);
    }

    /// <summary>The bar under <paramref name="x"/>; -1 beside them, and over one still to come.</summary>
    internal int BarAt(double x)
    {
        if (Bars is not { Count: > 0 } bars || x < Left || x >= ActualWidth) return -1;
        int i = Math.Clamp((int)((x - Left) / Plot.Width * bars.Count), 0, bars.Count - 1);
        return bars[i].Tip is null ? -1 : i;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int at = BarAt(e.GetPosition(this).X);
        if (at == _hover) return;
        _hover = at;
        InvalidateVisual();
        if (at < 0)
        {
            _tip.IsOpen = false;
            return;
        }
        var column = Column(at, Bars!.Count);
        _tip.Tip = Bars[at].Tip;
        _tip.PlacementTarget = this;
        double x = column.Right + 12;
        if (Window.GetWindow(this) is { } window && TranslatePoint(new Point(x + RichHover.Width, 0), window).X > window.ActualWidth)
            x = column.Left - 12 - RichHover.Width;
        _tip.HorizontalOffset = x;
        _tip.VerticalOffset = 0;
        _tip.IsOpen = IsLoaded;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Leave();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Bars is not { Count: > 0 } bars || ActualWidth < Left + 40 || ActualHeight < 60) return;
        var plot = Plot;
        double Y(double pct) => plot.Bottom - Math.Clamp(pct, 0, 100) / 100 * plot.Height;

        var grid = new Pen(ChartPaint.Grid, 1);
        grid.Freeze();
        foreach (int pct in new[] { 0, 50, 100 })
        {
            double y = Math.Round(Y(pct)) + 0.5;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var word = ChartPaint.Format(this, $"{pct}%", TextSize.MiniPlus, ChartPaint.Label);
            dc.DrawText(word, new Point(plot.Left - 8 - word.Width, y - word.Height / 2));
        }

        if (_hover >= 0 && _hover < bars.Count) RichHover.Lit(dc, Column(_hover, bars.Count));

        var soft = Brush.CloneCurrentValue();
        soft.Opacity = 0.28;
        soft.Freeze();
        double slot = plot.Width / bars.Count, width = Math.Max(1, slot * 0.64);
        for (int i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            double x = plot.Left + i * slot + (slot - width) / 2, r = Math.Min(2, width / 2);
            if (bar.Axis.Length > 0)
            {
                var word = ChartPaint.Format(this, bar.Axis, TextSize.MiniPlus, ChartPaint.Label);
                double wx = Math.Clamp(x + width / 2 - word.Width / 2, plot.Left, Math.Max(plot.Left, plot.Right - word.Width));
                dc.DrawText(word, new Point(wx, plot.Bottom + 5));
            }
            if (bar.ToCome || bar.Average is not double average) continue;
            double ya = Math.Min(Y(average), plot.Bottom - 1);
            if (bar.Highest is double most && Y(most) < ya) dc.DrawRoundedRectangle(soft, null, new Rect(x, Y(most), width, plot.Bottom - Y(most)), r, r);
            dc.DrawRoundedRectangle(Brush, null, new Rect(x, ya, width, plot.Bottom - ya), r, r);
        }
        if (Usual is double usual) ChartPaint.UsualLine(dc, plot.Left, plot.Right, Y(usual));
    }
}
