using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rigsight.Controls;

/// <summary>
/// Content that waited behind a loader comes in as a page does: it fades in and rises into place when what it's bound to
/// turns true (<c>ctl:FadeUp.When="{Binding Ready}"</c>; 2026-12-18, an opened play on Games). Opacity and a move only;
/// nothing with Windows' animation effects off.
/// </summary>
public static class FadeUp
{
    public static readonly DependencyProperty WhenProperty = DependencyProperty.RegisterAttached(
        "When", typeof(bool), typeof(FadeUp), new PropertyMetadata(false, OnChanged));

    public static bool GetWhen(DependencyObject d) => (bool)d.GetValue(WhenProperty);
    public static void SetWhen(DependencyObject d, bool value) => d.SetValue(WhenProperty, value);

    /// <summary>How far below its place it starts, as a page does.</summary>
    internal const double Rise = 8;

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || d is not UIElement element || !Services.Motion.Enabled) return;
        // Its own move: one from a template would be frozen and shared.
        var move = new TranslateTransform();
        element.RenderTransform = move;
        var fade = new DoubleAnimation(0, 1, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = FillBehavior.Stop };
        // Both taken off by hand when it ends, as Motion.PopIn does: an ended fade or move left attached keeps the text
        // drawn soft until memory is next tidied.
        fade.Completed += (_, _) =>
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            if (element.RenderTransform == move) element.RenderTransform = Transform.Identity;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Rise, 0, Services.Motion.Reveal) { EasingFunction = Services.Motion.Ease, FillBehavior = FillBehavior.Stop });
    }
}
