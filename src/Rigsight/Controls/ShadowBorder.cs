using System.Windows;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// A pop-up's box with its soft shadow drawn behind it. A DropShadowEffect on the box turned everything in it into a
/// picture, which the zoom (Ctrl + wheel) then stretched: at 110% its text had half the sharpness of the page's (measured
/// 2026-11-30, the Ask pop-up). Never put an effect on anything that holds text: use this.
/// </summary>
public sealed class ShadowBorder : SmoothBorder
{
    public static readonly DependencyProperty BlurProperty = DependencyProperty.Register(nameof(Blur), typeof(double), typeof(ShadowBorder), new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(nameof(Depth), typeof(double), typeof(ShadowBorder), new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(nameof(Strength), typeof(double), typeof(ShadowBorder), new FrameworkPropertyMetadata(0.45, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DirectionProperty = DependencyProperty.Register(nameof(Direction), typeof(double), typeof(ShadowBorder), new FrameworkPropertyMetadata(315.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How far the shadow spreads, how far it falls, how dark it is and which way (as a DropShadowEffect's own four).</summary>
    public double Blur { get => (double)GetValue(BlurProperty); set => SetValue(BlurProperty, value); }
    public double Depth { get => (double)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }
    public double Strength { get => (double)GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }
    public double Direction { get => (double)GetValue(DirectionProperty); set => SetValue(DirectionProperty, value); }

    private (double Blur, double Strength) _key;
    private SolidColorBrush[] _steps = [];

    // Rings a pixel apart, from the outermost in, each adding what brings the shadow to its own darkness there.
    private void EnsureSteps()
    {
        if (_key == (Blur, Strength)) return;
        _key = (Blur, Strength);
        int n = Math.Max(1, (int)Math.Round(Blur));
        _steps = new SolidColorBrush[n];
        double before = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (i + 1.0) / n, dark = Strength * t * t * (3 - 2 * t);
            double add = 1 - (1 - dark) / (1 - before);
            before = dark;
            _steps[i] = new SolidColorBrush(Colors.Black) { Opacity = add };
            _steps[i].Freeze();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        EnsureSteps();
        double turn = Direction * Math.PI / 180, dx = Depth * Math.Cos(turn), dy = -Depth * Math.Sin(turn), r = CornerRadius.TopLeft;
        for (int i = 0; i < _steps.Length; i++)
        {
            double o = _steps.Length / 2.0 - i;
            double w = ActualWidth + 2 * o, h = ActualHeight + 2 * o;
            if (w <= 0 || h <= 0) break;
            double c = Math.Max(0, r + o);
            dc.DrawRoundedRectangle(_steps[i], null, new Rect(dx - o, dy - o, w, h), c, c);
        }
        base.OnRender(dc);
    }
}
