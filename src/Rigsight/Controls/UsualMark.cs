using System.Windows;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// An app's usual on its Memory bar: an upright dashed line at <see cref="At"/> (a share of the bar, 0 to 100), a little
/// taller than the bar (the user, 2026-11-30: a line, not the box over the bar it was). Nothing on it is clicked.
/// </summary>
public sealed class UsualMark : FrameworkElement
{
    public static readonly DependencyProperty AtProperty = DependencyProperty.Register(
        nameof(At), typeof(double), typeof(UsualMark), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(UsualMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((UsualMark)d)._pen = null));

    /// <summary>Where its usual falls on the bar (0 to 100).</summary>
    public double At { get => (double)GetValue(AtProperty); set => SetValue(AtProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    private Pen? _pen;

    public UsualMark()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    protected override Size MeasureOverride(Size available) => new(0, 16);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0 || Stroke is not { } stroke) return;
        double x = Math.Clamp(Math.Round(Math.Clamp(At, 0, 100) / 100 * w) + 0.5, 1, Math.Max(1, w - 1));
        // On a dark gap cut in the bar, so it shows on the bar whatever its colour.
        var gap = new Pen(ChartPaint.Backdrop, 4);
        gap.Freeze();
        dc.DrawLine(gap, new Point(x, 0), new Point(x, h));
        // Not frozen: freezing it would freeze the theme's own brush with it.
        _pen ??= new Pen(stroke, 1.4) { DashStyle = new DashStyle([2, 1.6], 0) };
        dc.DrawLine(_pen, new Point(x, 0), new Point(x, h));
    }
}
