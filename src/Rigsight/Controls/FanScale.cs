using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rigsight.Controls;

/// <summary>
/// The scale of a fan's "Follows" band (1.24, approved mock-up): the heat it follows with where the fans start (the silent
/// point) marked and the heat now as a dot that glides along it, or a set speed's slowest to fastest with the speed now.
/// </summary>
public sealed class FanScale : FrameworkElement
{
    private static DependencyProperty Reg(string name, Type type, object? value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, type, typeof(FanScale), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    public static readonly DependencyProperty LowProperty = Reg(nameof(Low), typeof(double), 0.0);
    public static readonly DependencyProperty HighProperty = Reg(nameof(High), typeof(double), 1.0);
    public static readonly DependencyProperty FillFromProperty = Reg(nameof(FillFrom), typeof(double), 0.0);
    public static readonly DependencyProperty FillToProperty = Reg(nameof(FillTo), typeof(double), 1.0);
    public static readonly DependencyProperty HasMarkProperty = Reg(nameof(HasMark), typeof(bool), false);
    public static readonly DependencyProperty LowTextProperty = Reg(nameof(LowText), typeof(string), "");
    public static readonly DependencyProperty HighTextProperty = Reg(nameof(HighText), typeof(string), "");
    public static readonly DependencyProperty MarkTextProperty = Reg(nameof(MarkText), typeof(string), "");
    public static readonly DependencyProperty IsRangeProperty = Reg(nameof(IsRange), typeof(bool), false);
    public static readonly DependencyProperty NowTextProperty = Reg(nameof(NowText), typeof(string), "");
    public static readonly DependencyProperty BrushProperty = Reg(nameof(Brush), typeof(Brush), Brushes.DeepSkyBlue);
    public static readonly DependencyProperty NowProperty = Reg(nameof(Now), typeof(double), double.NaN, (d, e) => ((FanScale)d).Move((double)e.OldValue, (double)e.NewValue));
    private static readonly DependencyProperty ShownProperty = Reg("Shown", typeof(double), double.NaN);

    /// <summary>The scale's ends, and where its stronger part runs from and to (from the silent point up; a set speed's slowest to fastest).</summary>
    public double Low { get => (double)GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public double High { get => (double)GetValue(HighProperty); set => SetValue(HighProperty, value); }
    public double FillFrom { get => (double)GetValue(FillFromProperty); set => SetValue(FillFromProperty, value); }
    public double FillTo { get => (double)GetValue(FillToProperty); set => SetValue(FillToProperty, value); }
    /// <summary>The silent point is known: a line at <see cref="FillFrom"/> with <see cref="MarkText"/> over it.</summary>
    public bool HasMark { get => (bool)GetValue(HasMarkProperty); set => SetValue(HasMarkProperty, value); }
    public string LowText { get => (string)GetValue(LowTextProperty); set => SetValue(LowTextProperty, value); }
    public string HighText { get => (string)GetValue(HighTextProperty); set => SetValue(HighTextProperty, value); }
    public string MarkText { get => (string)GetValue(MarkTextProperty); set => SetValue(MarkTextProperty, value); }
    /// <summary>A set speed: the end labels stand at the stronger part's ends.</summary>
    public bool IsRange { get => (bool)GetValue(IsRangeProperty); set => SetValue(IsRangeProperty, value); }
    /// <summary>Under the dot: "GPU 63° now", "1,771 now".</summary>
    public string NowText { get => (string)GetValue(NowTextProperty); set => SetValue(NowTextProperty, value); }
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    /// <summary>The reading now (NaN: none, no dot).</summary>
    public double Now { get => (double)GetValue(NowProperty); set => SetValue(NowProperty, value); }

    private const double Dot = 6.5;

    // The dot glides as every live figure does (see LiveText): on screen, with Windows' animations on.
    private void Move(double from, double to)
    {
        if (double.IsNaN(from) || double.IsNaN(to) || !IsVisible || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(ShownProperty, null);
            SetValue(ShownProperty, to);
            return;
        }
        double shown = (double)GetValue(ShownProperty);
        SetValue(ShownProperty, to);
        var glide = new DoubleAnimation(double.IsNaN(shown) ? from : shown, to, LiveText.Glide) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(glide, 30);
        BeginAnimation(ShownProperty, glide, HandoffBehavior.SnapshotAndReplace);
    }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, 48);

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 60 || High <= Low) return;
        const double top = 20, h = 8;
        double X(double v) => Math.Clamp((v - Low) / (High - Low), 0, 1) * ActualWidth;
        Brush Faded(double opacity)
        {
            var b = Brush.Clone();
            b.Opacity = opacity;
            b.Freeze();
            return b;
        }
        dc.DrawRoundedRectangle(Faded(0.16), null, new Rect(0, top, ActualWidth, h), 4, 4);
        double a = X(FillFrom), z = X(FillTo);
        if (z - a >= 1)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, top, ActualWidth, h), 4, 4));
            dc.DrawRectangle(Faded(0.7), null, new Rect(a, top, z - a, h));
            dc.Pop();
        }
        FormattedText Text(string s, Brush b) => ChartPaint.Format(this, s, 11, b);
        double Centre(FormattedText t, double x) => Math.Clamp(x - t.Width / 2, 0, Math.Max(0, ActualWidth - t.Width));
        var low = Text(LowText, ChartPaint.Faint);
        var high = Text(HighText, ChartPaint.Faint);
        if (IsRange)
        {
            // Close together, the two are kept apart.
            double lx = Centre(low, a), hx = Math.Max(Centre(high, z), lx + low.Width + 8);
            dc.DrawText(low, new Point(lx, 0));
            dc.DrawText(high, new Point(Math.Min(hx, ActualWidth - high.Width), 0));
        }
        else
        {
            double from = 0, to = ActualWidth;
            if (HasMark)
            {
                dc.DrawRectangle(ChartPaint.Muted, null, new Rect(Math.Round(a) - 1, top - 6, 2, h + 12));
                var mark = Text(MarkText, ChartPaint.Faint);
                double x = Centre(mark, a);
                dc.DrawText(mark, new Point(x, 0));
                (from, to) = (x - 8, x + mark.Width + 8);
                if (low.Width <= from) dc.DrawText(low, new Point(0, 0));
                if (ActualWidth - high.Width >= to) dc.DrawText(high, new Point(ActualWidth - high.Width, 0));
            }
            else
            {
                dc.DrawText(low, new Point(0, 0));
                dc.DrawText(high, new Point(ActualWidth - high.Width, 0));
            }
        }
        double now = (double)GetValue(ShownProperty);
        if (double.IsNaN(now)) return;
        // No ring round it, and a little over the bar's height (the user, 2026-11-30: too big with its black edge).
        double nx = Math.Clamp(X(now), Dot, ActualWidth - Dot);
        dc.DrawEllipse(Brush, null, new Point(nx, top + h / 2), Dot, Dot);
        var text = Text(NowText, ChartPaint.TextBrush);
        dc.DrawText(text, new Point(Centre(text, nx), top + h + 6));
    }
}
