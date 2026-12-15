using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rigsight.Controls;

/// <summary>
/// Progress drawn along a tile's own rounded edge, from the top middle round clockwise (approved mock-up 2026-12-15, the
/// folded sidebar's update tile: the user saw a plain arrow while the update downloaded, "no indication of whether it is
/// downloading"). <see cref="Share"/> 0 to 100 draws that share of the edge; <see cref="Turning"/> draws a short arc going
/// round instead, for work with no share to show (installing). Neither: nothing. 2 px, over the tile's 1 px edge, so it
/// reads as more than the edge itself; a full edge is the Ready tile's own, never drawn here.
/// </summary>
public sealed class EdgeProgress : FrameworkElement
{
    /// <summary>How much of the edge the moving arc takes.</summary>
    private const double ArcShare = 0.22;

    /// <summary>One time round for the moving arc: the spinner's own pace (a loop, not a transition).</summary>
    private static readonly TimeSpan Round = TimeSpan.FromSeconds(1.6);

    public static readonly DependencyProperty ShareProperty = DependencyProperty.RegisterAttached(
        "Share", typeof(double), typeof(EdgeProgress), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>On a tile's button: how far along (0 to 100); NaN, the default, for none.</summary>
    public static double GetShare(DependencyObject d) => (double)d.GetValue(ShareProperty);
    public static void SetShare(DependencyObject d, double value) => d.SetValue(ShareProperty, value);

    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }

    public static readonly DependencyProperty TurningProperty = DependencyProperty.RegisterAttached(
        "Turning", typeof(bool), typeof(EdgeProgress), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits,
            (d, _) => (d as EdgeProgress)?.Turn()));

    /// <summary>On a tile's button: work going on with no share to show.</summary>
    public static bool GetTurning(DependencyObject d) => (bool)d.GetValue(TurningProperty);
    public static void SetTurning(DependencyObject d, bool value) => d.SetValue(TurningProperty, value);

    public bool Turning { get => (bool)GetValue(TurningProperty); set => SetValue(TurningProperty, value); }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(EdgeProgress), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(EdgeProgress), new FrameworkPropertyMetadata(Corner.Control.TopLeft, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The tile's corner (its outer edge's).</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>Where the moving arc is, in times round (0 to 1).</summary>
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(EdgeProgress), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Thick = 2;
    private AnimationClock? _clock;

    public EdgeProgress()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Turn();
    }

    /// <summary>
    /// The arc goes round only while it shows. The clock is held and taken off WPF's timeline when it stops, as the
    /// spinner's is: a repeating animation only replaced by nothing keeps the window from resting until memory is tidied.
    /// With Windows' animations off it stands at the top.
    /// </summary>
    private void Turn()
    {
        bool on = Turning && IsVisible && Services.Motion.Enabled;
        if (on == _clock is not null) return;
        _clock?.Controller?.Remove();
        _clock = on ? new DoubleAnimation(0, 1, Round) { RepeatBehavior = RepeatBehavior.Forever }.CreateClock() : null;
        ApplyAnimationClock(PhaseProperty, _clock);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Stroke is null || ActualWidth <= 2 * Thick || ActualHeight <= 2 * Thick) return;
        double share = Turning ? ArcShare : double.IsNaN(Share) ? 0 : Math.Clamp(Share / 100, 0, 1);
        if (share <= 0) return;
        // The edge's middle line: half the stroke in from the tile's outer edge, its corner as much smaller.
        var box = new Rect(Thick / 2, Thick / 2, ActualWidth - Thick, ActualHeight - Thick);
        double r = Math.Max(0, Math.Min(Radius - Thick / 2, Math.Min(box.Width, box.Height) / 2));
        double length = 2 * (box.Width + box.Height) - 8 * r + 2 * Math.PI * r;
        double start = Turning ? (double)GetValue(PhaseProperty) : 0;
        var pen = new Pen(Stroke, Thick)
        {
            // In units of the stroke's thickness: the part drawn, then a gap the rest of the way round.
            DashStyle = new DashStyle([share * length / Thick, length / Thick], -start * length / Thick),
            DashCap = PenLineCap.Flat,
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, Outline(box, r));
    }

    /// <summary>The rounded edge as one line from the top middle, clockwise, back to the top middle.</summary>
    private static StreamGeometry Outline(Rect b, double r)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double midX = b.Left + b.Width / 2;
            var corner = new Size(r, r);
            c.BeginFigure(new Point(midX, b.Top), isFilled: false, isClosed: false);
            c.LineTo(new Point(b.Right - r, b.Top), true, false);
            c.ArcTo(new Point(b.Right, b.Top + r), corner, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(b.Right, b.Bottom - r), true, false);
            c.ArcTo(new Point(b.Right - r, b.Bottom), corner, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(b.Left + r, b.Bottom), true, false);
            c.ArcTo(new Point(b.Left, b.Bottom - r), corner, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(b.Left, b.Top + r), true, false);
            c.ArcTo(new Point(b.Left + r, b.Top), corner, 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(midX, b.Top), true, false);
        }
        g.Freeze();
        return g;
    }
}
